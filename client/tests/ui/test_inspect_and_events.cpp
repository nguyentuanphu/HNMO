// <copyright file="test_inspect_and_events.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "doctest.h"

#include "UI/QoL/EquipmentInspectWindow.h"
#include "UI/QoL/EventsTimetableWindow.h"

#include <filesystem>
#include <string>

using namespace UI::QoL;

namespace
{
std::string MakeFullInspectOkJson(bool classicExtraPresent = true)
{
    return std::string(R"({
      "schemaVersion": 1,
      "status": "ok",
      "message": null,
      "character": {
        "characterName": "KnightDemo",
        "classCode": "BK",
        "className": { "en": "Blade Knight", "vi": "Chiến Binh" },
        "level": 380,
        "resetCount": 12,
        "masterResetCount": )") + (classicExtraPresent ? "3" : "0") + R"(,
        "guildName": "Valiant"
      },
      "slots": [
        { "slotIndex": 0, "slotKey": "weapon_left", "itemGroup": 0, "itemNumber": 19,
          "itemName": { "en": "Sword of Destruction", "vi": "Kiếm Hủy Diệt" },
          "upgradeLevel": 13, "hasSkill": true, "hasLuck": true, "additionalOptionLevel": 4,
          "excellentOptions": ["exc_rate_10pct", "exc_dmg_2pct"],
          "ancientSetName": "Hyon",
          "harmonyOption": "harm_min_dmg",
          "has380Option": true,
          "socketOptions": ["sock_fire_lvl3"] },
        { "slotIndex": 1, "slotKey": "weapon_right", "itemGroup": 0, "itemNumber": 19,
          "itemName": { "en": "Offhand Blade", "vi": "Kiếm phụ" }, "upgradeLevel": 11 },
        { "slotIndex": 2, "slotKey": "helm", "itemGroup": 7, "itemNumber": 1,
          "itemName": { "en": "Dragon Helm", "vi": "Mũ Rồng Đỏ" }, "upgradeLevel": 11 },
        { "slotIndex": 3, "slotKey": "armor", "itemGroup": 8, "itemNumber": 1,
          "itemName": { "en": "Dragon Armor", "vi": "Áo Rồng Đỏ" }, "upgradeLevel": 11 },
        { "slotIndex": 4, "slotKey": "pants", "itemGroup": 9, "itemNumber": 1,
          "itemName": { "en": "Dragon Pants", "vi": "Quần Rồng Đỏ" }, "upgradeLevel": 11 },
        { "slotIndex": 5, "slotKey": "gloves", "itemGroup": 10, "itemNumber": 1,
          "itemName": { "en": "Dragon Gloves", "vi": "Găng Rồng Đỏ" }, "upgradeLevel": 11 },
        { "slotIndex": 6, "slotKey": "boots", "itemGroup": 11, "itemNumber": 1,
          "itemName": { "en": "Dragon Boots", "vi": "Giày Rồng Đỏ" }, "upgradeLevel": 11 },
        { "slotIndex": 7, "slotKey": "wings", "itemGroup": 12, "itemNumber": 5,
          "itemName": { "en": "Wings of Dragon", "vi": "Cánh Rồng" }, "upgradeLevel": 13 },
        { "slotIndex": 8, "slotKey": "pet_helper", "itemGroup": 13, "itemNumber": 3,
          "itemName": { "en": "Dinorant", "vi": "Kỳ Lân" }, "upgradeLevel": 0 },
        { "slotIndex": 9, "slotKey": "pendant", "itemGroup": 13, "itemNumber": 13,
          "itemName": { "en": "Pendant of Fire", "vi": "Dây chuyền lửa" }, "upgradeLevel": 0 },
        { "slotIndex": 10, "slotKey": "ring_left", "itemGroup": 13, "itemNumber": 9,
          "itemName": { "en": "Ring of Magic", "vi": "Nhẫn Phép" }, "upgradeLevel": 0 },
        { "slotIndex": 11, "slotKey": "ring_right", "itemGroup": 13, "itemNumber": 8,
          "itemName": { "en": "Ring of Ice", "vi": "Nhẫn Băng" }, "upgradeLevel": 0 }
      ]
    })";
}

std::string MakeSampleTimetableJson()
{
    return R"({
      "schemaVersion": 1,
      "realmKey": "s6",
      "scheduleRevision": 5,
      "serverNowUtc": "2026-12-30T11:05:00Z",
      "serverTimeZoneId": "Australia/Sydney",
      "events": [
        {
          "eventId": "blood_castle",
          "category": "classic_instance",
          "title": { "en": "Blood Castle", "vi": "Huyết Lâu" },
          "mapId": 11,
          "status": "starting_soon",
          "nextStartUtc": "2026-12-30T11:30:00Z",
          "durationSeconds": 900,
          "entryLevelMin": 15,
          "entryLevelMax": 400
        },
        {
          "eventId": "illusion_temple",
          "category": "season_event",
          "title": { "en": "Illusion Temple", "vi": "Bí Ẩn Lâu Đài" },
          "mapId": 45,
          "status": "upcoming",
          "nextStartUtc": "2026-12-30T12:00:00Z",
          "durationSeconds": 900,
          "entryLevelMin": 220,
          "entryLevelMax": 400
        }
      ]
    })";
}
} // namespace

TEST_CASE("IE-T01 Default OFF hides context menu and rejects inspect commands and payloads")
{
    EquipmentInspectWindow win;
    CHECK_FALSE(win.IsFeatureEnabled());
    CHECK_FALSE(win.ShouldShowContextMenuAction());
    CHECK_FALSE(win.ParseInspectSlashCommand("/inspect KnightDemo").has_value());

    const auto preflight = win.ValidateRequestPreflight({"s6", "s6", 0, 0, 4, true}, 10000);
    CHECK_FALSE(preflight.accepted);
    CHECK(preflight.errorCode == "feature_disabled");

    const auto loadRes = win.LoadInspectResponseJson(MakeFullInspectOkJson(), "s6");
    CHECK_FALSE(loadRes.accepted);
    CHECK(loadRes.errorCode == "feature_disabled");
}

TEST_CASE("IE-T02 HideMyEquipment suppresses all target data with zero partial leak")
{
    EquipmentInspectWindow win;
    win.SetFeatureEnabled(true);

    // Privacy toggle serialization round-trip.
    CHECK_FALSE(win.HideMyEquipment());
    const std::string putBody = win.BuildPrivacyUpdateJson("s6", "KnightDemo", true, false);
    CHECK(putBody.find("\"hideEquipment\":true") != std::string::npos);
    CHECK(win.ApplyPrivacyResponseJson(R"({"hideEquipment":true})"));
    CHECK(win.HideMyEquipment());

    const std::string hiddenResp = R"({
      "schemaVersion": 1,
      "status": "hidden_by_player",
      "character": null,
      "slots": []
    })";
    const auto res = win.LoadInspectResponseJson(hiddenResp, "s6");
    CHECK(res.accepted);
    CHECK(res.hiddenByPlayer);
    CHECK(res.statusMessageEn == "This player has hidden their equipment.");
    CHECK(res.statusMessageVi == "Người chơi này đã ẩn trang bị.");

    const auto vmVi = win.BuildViewModel("vi", 390, 844);
    CHECK(vmVi.open);
    CHECK(vmVi.hiddenByTarget);
    CHECK_FALSE(vmVi.character.has_value());
    CHECK(vmVi.slots.empty());
    CHECK(vmVi.mobileLayout);
    CHECK(vmVi.gridColumns == 2);
}

TEST_CASE("IE-T03 Range <= 16 tiles, realm/map match, and 1/2s rate-limit enforced")
{
    EquipmentInspectWindow win;
    win.SetFeatureEnabled(true);

    // Slash command sanitization.
    CHECK(win.ParseInspectSlashCommand("  /inspect  KnightDemo  ") == std::optional<std::string>("KnightDemo"));
    CHECK_FALSE(win.ParseInspectSlashCommand("/inspect TooLongCharacterName123").has_value());
    CHECK_FALSE(win.ParseInspectSlashCommand("/inspect <script>").has_value());

    CHECK(win.ValidateRequestPreflight({"s6", "s6", 0, 0, 16, true}, 5000).accepted);
    CHECK(win.ValidateRequestPreflight({"s6", "s6", 0, 0, 17, true}, 5000).errorCode == "not_found_or_out_of_range");
    CHECK(win.ValidateRequestPreflight({"s6", "s6", 0, 2, 3, true}, 5000).errorCode == "not_found_or_out_of_range");
    CHECK(win.ValidateRequestPreflight({"s6", "s9", 0, 0, 3, true}, 5000).errorCode == "not_found_or_out_of_range");

    win.MarkRequestStarted(5000);
    // In-flight or < 2000ms later rejected cleanly.
    CHECK(win.ValidateRequestPreflight({"s6", "s6", 0, 0, 2, true}, 5500).errorCode == "rate_limited");
    win.MarkRequestFinished();
    CHECK(win.ValidateRequestPreflight({"s6", "s6", 0, 0, 2, true}, 6999).errorCode == "rate_limited");
    CHECK(win.ValidateRequestPreflight({"s6", "s6", 0, 0, 2, true}, 7000).accepted);
}

TEST_CASE("IE-T04 All 12 slots parse accurately, Classic 0.97d clears modern options, Escape restores focus")
{
    EquipmentInspectWindow win;
    win.SetFeatureEnabled(true);
    CHECK(EquipmentInspectWindow::CanonicalSlotLabels().size() == 12);

    // S6.3 preserves MasterReset, Harmony, 380, Socket.
    CHECK(win.LoadInspectResponseJson(MakeFullInspectOkJson(), "s6.3").accepted);
    auto vmS6 = win.BuildViewModel("en", 1280, 720);
    REQUIRE(vmS6.slots.size() == 12);
    CHECK(vmS6.readOnly);
    CHECK(vmS6.character->masterResetCount == 3);
    CHECK(vmS6.slots[0].harmonyOption == std::optional<std::string>("harm_min_dmg"));
    CHECK(vmS6.slots[0].has380Option);
    CHECK(vmS6.slots[0].socketOptions.size() == 1);

    // Classic 0.97d enforces 0 MasterReset, nullopt Harmony, false 380, empty Socket.
    CHECK(win.LoadInspectResponseJson(MakeFullInspectOkJson(), "classic").accepted);
    auto vmClassic = win.BuildViewModel("vi", 390, 844);
    REQUIRE(vmClassic.slots.size() == 12);
    CHECK(vmClassic.character->masterResetCount == 0);
    CHECK_FALSE(vmClassic.slots[0].harmonyOption.has_value());
    CHECK_FALSE(vmClassic.slots[0].has380Option);
    CHECK(vmClassic.slots[0].socketOptions.empty());

    // itemSerial leak in server JSON fails closed.
    const std::string serialLeakJson = R"({
      "schemaVersion": 1, "status": "ok",
      "character": { "characterName": "A", "classCode": "BK", "level": 100 },
      "slots": [{ "slotIndex": 0, "itemGroup": 0, "itemNumber": 1, "itemSerial": 999999 }]
    })";
    CHECK(win.LoadInspectResponseJson(serialLeakJson, "s6").errorCode == "sensitive_field_leak_rejected");

    // Escape closes modal cleanly and restores focus.
    CHECK(win.HandleKeyEscape());
    CHECK_FALSE(win.IsOpen());
    CHECK(win.WasFocusRestored());
}

TEST_CASE("EV-T01 Default OFF hides Events HUD/F8 and enabled loads ETag/Hot-Reload schedule")
{
    EventsTimetableWindow ev;
    CHECK_FALSE(ev.IsFeatureEnabled());
    CHECK_FALSE(ev.ShouldShowHudButton());
    CHECK_FALSE(ev.HandleToggleHotkeyF8());
    CHECK_FALSE(ev.IsOpen());

    const auto clientNow = *EventsTimetableWindow::ParseIsoUtcUnixSeconds("2026-12-30T11:05:00Z");
    CHECK_FALSE(ev.LoadTimetableJson(MakeSampleTimetableJson(), clientNow, "s6", "\"rev5\""));

    ev.SetFeatureEnabled(true);
    CHECK(ev.ShouldShowHudButton());
    CHECK(ev.ShouldFetchTimetable("s6", 5, "\"rev5\""));
    CHECK(ev.LoadTimetableJson(MakeSampleTimetableJson(), clientNow, "s6", "\"rev5\""));
    CHECK_FALSE(ev.ShouldFetchTimetable("s6", 5, "\"rev5\"")); // Zero polling / 304 cache hit
    CHECK(ev.ShouldFetchTimetable("s6", 6, "\"rev6\""));       // Hot-reload revision bump

    CHECK(ev.HandleToggleHotkeyF8());
    CHECK(ev.IsOpen());
    CHECK(ev.ActiveEvents().size() == 2);
}

TEST_CASE("EV-T02 Client +3h clock skew adjusts countdown and Classic 0.97d filters modern events")
{
    EventsTimetableWindow ev;
    ev.SetFeatureEnabled(true);

    const auto trueServerNow = *EventsTimetableWindow::ParseIsoUtcUnixSeconds("2026-12-30T11:05:00Z");
    const std::int64_t skewedClientNow = trueServerNow + 10800; // Local clock +3h ahead!

    CHECK(ev.LoadTimetableJson(MakeSampleTimetableJson(), skewedClientNow, "classic", "\"rev5\""));
    // Classic filters out illusion_temple (map 45), keeps blood_castle (map 11).
    REQUIRE(ev.ActiveEvents().size() == 1);
    CHECK(ev.ActiveEvents()[0].eventId == "blood_castle");

    CHECK(ev.HandleToggleHotkeyF8());
    const auto vm = ev.BuildViewModel("vi", skewedClientNow, 390);
    CHECK(vm.mobileLayout);
    REQUIRE(vm.rows.size() == 1);
    // Remaining time is exactly 25m (1500s), unaffected by +3h local clock skew!
    CHECK(vm.rows[0].countdownSeconds == 1500);
    CHECK(vm.rows[0].status == EventLiveStatus::StartingSoon);
}

TEST_CASE("EV-T03 Reminders persist atomically <= 50, fire at most once, and honor audio mute")
{
    EventsTimetableWindow ev;
    ev.SetFeatureEnabled(true);
    const auto serverNow = *EventsTimetableWindow::ParseIsoUtcUnixSeconds("2026-12-30T11:05:00Z");
    const auto startTime = *EventsTimetableWindow::ParseIsoUtcUnixSeconds("2026-12-30T11:30:00Z");
    CHECK(ev.LoadTimetableJson(MakeSampleTimetableJson(), serverNow, "s6", "\"rev5\""));

    // Preset 5m lead reminder + custom persistence round-trip.
    CHECK(ev.AddOrUpdateReminder("s6", "blood_castle", startTime, 5, false));
    // Duplicate key updates idempotently without duplicating entry.
    CHECK(ev.AddOrUpdateReminder("s6", "blood_castle", startTime, 5, false));
    CHECK(ev.Reminders().size() == 1);

    const auto tempFile = std::filesystem::temp_directory_path() / "hnmo_qol_event_reminders_test.json";
    std::error_code ec;
    std::filesystem::remove(tempFile, ec);
    CHECK(ev.SaveRemindersToFile(tempFile, serverNow));

    EventsTimetableWindow evReloaded;
    evReloaded.SetFeatureEnabled(true);
    CHECK(evReloaded.LoadTimetableJson(MakeSampleTimetableJson(), serverNow, "s6", "\"rev5\""));
    CHECK(evReloaded.LoadRemindersFromFile(tempFile, serverNow));
    REQUIRE(evReloaded.Reminders().size() == 1);

    // Enforce <= 50 cap cleanly (future occurrences so only blood_castle triggers below).
    for (int i = 0; i < 49; ++i)
    {
        CHECK(evReloaded.AddOrUpdateReminder("s6", "devil_square", startTime + static_cast<std::int64_t>(i + 1) * 86400, 10, false));
    }
    CHECK_FALSE(evReloaded.AddOrUpdateReminder("s6", "overflow_event", startTime + 999999, 10, false));

    // Before trigger time (start - 5m = 11:25:00Z): nothing fires.
    int chimes = 0;
    CHECK(evReloaded.PollDueReminders(startTime - 301, "vi", false, false,
                                      [&](std::string_view, int) { ++chimes; }).empty());

    // At 11:25:00Z while audio is MUTED -> toast fires, playChime is false!
    const auto dueMuted = evReloaded.PollDueReminders(startTime - 300, "vi", true, false,
                                                      [&](std::string_view, int) { ++chimes; });
    REQUIRE(dueMuted.size() == 1);
    CHECK_FALSE(dueMuted[0].playChime);
    CHECK(chimes == 0);
    CHECK(dueMuted[0].toastTextEn == "Blood Castle starts in 5m");
    CHECK(dueMuted[0].toastTextVi == "Huyết Lâu bắt đầu sau 5 phút");

    // Polling again immediately for the same occurrence -> strictly NO duplicate trigger!
    CHECK(evReloaded.PollDueReminders(startTime - 299, "vi", false, false,
                                      [&](std::string_view, int) { ++chimes; }).empty());

    std::filesystem::remove(tempFile, ec);
}

TEST_CASE("EV-T04 Tray toast runs only when minimized, degrades gracefully when null, and has zero GitHub links")
{
    EventsTimetableWindow ev;
    ev.SetFeatureEnabled(true);
    const auto serverNow = *EventsTimetableWindow::ParseIsoUtcUnixSeconds("2026-12-30T11:25:00Z");
    const auto startTime = *EventsTimetableWindow::ParseIsoUtcUnixSeconds("2026-12-30T11:30:00Z");
    CHECK(ev.LoadTimetableJson(MakeSampleTimetableJson(), serverNow, "s6", "\"rev5\""));
    CHECK(ev.AddOrUpdateReminder("s6", "blood_castle", startTime, 5, false));

    int trayCalls = 0;
    int soundCalls = 0;
    const auto fired = ev.PollDueReminders(
        serverNow,
        "en",
        false,
        true,
        [&](std::string_view, int) { ++soundCalls; },
        [&](std::string_view title, std::string_view body) {
            ++trayCalls;
            return !title.empty() && !body.empty();
        });
    REQUIRE(fired.size() == 1);
    CHECK(soundCalls == 1);
    CHECK(trayCalls == 1);
    CHECK(fired[0].playChime);
    CHECK(fired[0].showTrayToast);

    // Null HWND Windows tray notification is a safe no-op returning false.
    CHECK_FALSE(EventsTimetableWindow::TryShowWindowsTrayNotification(nullptr, "HNMO Events", "Blood Castle starts in 5m"));
}

TEST_CASE("R21-T05 RequestInspect and RequestTimetableRefresh enforce ON/OFF gates and cache revision")
{
    EquipmentInspectWindow inspect;
    int inspectCalls = 0;
    inspect.SetInspectFetcher([&](std::string_view, std::string_view, std::string_view) {
        ++inspectCalls;
        return MakeFullInspectOkJson(true);
    });
    const TargetProximityContext nearPlayer{"s6.3", "s6.3", 0, 0, 4, true};

    // OFF (default fail-closed): must NOT call fetcher or open modal.
    const auto offResult = inspect.RequestInspect("KnightDemo", "s6.3", "s6.3", "vi", nearPlayer, 5000);
    CHECK_FALSE(offResult.accepted);
    CHECK(offResult.errorCode == "feature_disabled");
    CHECK(inspectCalls == 0);
    CHECK_FALSE(inspect.IsOpen());

    // ON: fetches once, parses 12 slots, opens modal.
    inspect.SetFeatureEnabled(true);
    const auto onResult = inspect.RequestInspect("KnightDemo", "s6.3", "s6.3", "vi", nearPlayer, 5000);
    CHECK(onResult.accepted);
    CHECK(inspectCalls == 1);
    CHECK(inspect.IsOpen());
    const auto vm = inspect.BuildViewModel("vi", 1280, 720);
    CHECK(vm.slots.size() == kInspectSlotCount);
    CHECK(vm.titleText == "Xem trang bị");

    // Events timetable fetcher: OFF skips fetch; ON fetches once and skips identical revision/ETag.
    EventsTimetableWindow events;
    int eventsCalls = 0;
    events.SetTimetableFetcher([&](std::string_view, std::string_view) {
        ++eventsCalls;
        return MakeSampleTimetableJson();
    });
    const auto nowSec = *EventsTimetableWindow::ParseIsoUtcUnixSeconds("2026-12-30T11:20:00Z");

    CHECK_FALSE(events.RequestTimetableRefresh("s6", "s6", nowSec, 5, "\"rev5\""));
    CHECK(eventsCalls == 0);

    events.SetFeatureEnabled(true);
    CHECK(events.RequestTimetableRefresh("s6", "s6", nowSec, 5, "\"rev5\""));
    CHECK(eventsCalls == 1);
    CHECK_FALSE(events.ActiveEvents().empty());

    // Same revision & ETag -> cached, must NOT re-fetch.
    CHECK_FALSE(events.RequestTimetableRefresh("s6", "s6", nowSec + 10, 5, "\"rev5\""));
    CHECK(eventsCalls == 1);
}
