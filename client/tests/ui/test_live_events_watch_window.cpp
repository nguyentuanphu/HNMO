// <copyright file="test_live_events_watch_window.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "App/stdafx.h"
#include "doctest.h"

#include "UI/QoL/LiveEventsWatchWindow.h"

using namespace UI::QoL;

TEST_CASE("CLiveEventsWatchWindow builds room list and spectator WebSocket URLs [ui][live-events]")
{
    CHECK(CLiveEventsWatchWindow::BuildRoomsUrl("") == "/portal/live-events/rooms");
    CHECK(CLiveEventsWatchWindow::BuildRoomsUrl("s6") == "/portal/live-events/rooms?realm=s6");
    CHECK(CLiveEventsWatchWindow::BuildRoomsUrl("s6.3") == "/portal/live-events/rooms?realm=s6.3");

    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("https://hnmo.example/", "s6", "s6-bc-4-0")
          == "wss://hnmo.example/portal/live-events/rooms/s6-bc-4-0/stream?realm=s6");
    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("http://localhost:8080", "s9", "s9-cs-0")
          == "ws://localhost:8080/portal/live-events/rooms/s9-cs-0/stream?realm=s9");
    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("wss://live.hnmo.example", "classic", "classic-ds-1")
          == "wss://live.hnmo.example/portal/live-events/rooms/classic-ds-1/stream?realm=classic");
}

TEST_CASE("CLiveEventsWatchWindow enforces strict read-only outbound guard [ui][live-events]")
{
    CHECK(CLiveEventsWatchWindow::IsAllowedOutboundText("{\"type\":\"ping\"}"));
    CHECK_FALSE(CLiveEventsWatchWindow::IsAllowedOutboundText("{\"type\":\"move\",\"x\":10,\"y\":20}"));
    CHECK_FALSE(CLiveEventsWatchWindow::IsAllowedOutboundText("{\"type\":\"chat\",\"text\":\"hi\"}"));
    CHECK_FALSE(CLiveEventsWatchWindow::IsAllowedOutboundText(""));
}

TEST_CASE("CLiveEventsWatchWindow handles Open, snapshot isolation, HeroAttacked, MainConnectionLost, and Leave [ui][live-events]")
{
    auto& win = CLiveEventsWatchWindow::Instance();
    win.Close(LiveEventError::None);

    bool enabled = false;
    const std::string roomsJson = R"({
        "enabled": true,
        "rooms": [
            {
                "roomId": "s6-cs-1",
                "realm": "s6",
                "eventKind": "CastleSiege",
                "eventLevel": 0,
                "mapId": 30,
                "mapName": "Valley of Loren",
                "mapNameVi": "Thung lũng Loren",
                "isPvp": true,
                "delaySeconds": 30,
                "healthHidden": true,
                "viewerCount": 3
            }
        ]
    })";
    REQUIRE(win.State().ParseRoomsJson(roomsJson, enabled));
    REQUIRE(enabled);

    // Refuses unsafe zone in-world.
    CHECK(win.Open(LiveWatchOriginScene::InWorld, "s6-cs-1", "s6", false, true)
          == LiveEventError::UnsafeZone);
    CHECK_FALSE(win.IsOpen());

    // Opens from character select.
    REQUIRE(win.Open(LiveWatchOriginScene::CharacterSelect, "s6-cs-1", "s6")
            == LiveEventError::None);
    CHECK(win.IsOpen());
    CHECK(win.State().Status() == LiveWatchStatus::Connecting);
    CHECK(win.Snapshot().mapId == 30);
    CHECK(win.Snapshot().frameCount == 0);
    CHECK(win.Model().showError);

    // Hello switches to watching; frame populates isolated SpectatorWorldSnapshot.
    REQUIRE(win.HandleStreamTextFrame(R"({"type":"hello","roomId":"s6-cs-1","mapId":30,"mapName":"Valley of Loren","isPvp":true,"delaySeconds":30,"healthHidden":true,"viewerCount":5})"));
    CHECK(win.State().Status() == LiveWatchStatus::Watching);
    CHECK(win.Model().showDelayBadge);
    CHECK(win.Model().showHealthBadge);

    REQUIRE(win.HandleStreamTextFrame(R"({"type":"frame","mapId":30,"actors":[{"id":"a1","name":"HeroA","x":120.5,"y":90.25,"hpPercent":75,"visible":true}]})"));
    REQUIRE(win.Snapshot().frameCount == 1);
    REQUIRE(win.Snapshot().actors.size() == 1);
    CHECK(win.Snapshot().actors[0].id == "a1");
    CHECK(win.Snapshot().actors[0].name == "HeroA");
    CHECK(win.Snapshot().actors[0].x == doctest::Approx(120.5f));
    CHECK(win.Snapshot().actors[0].y == doctest::Approx(90.25f));
    // PvP room has healthHidden=true so HP percentage must be masked (-1).
    CHECK(win.Snapshot().actors[0].hpPercent == -1);
    CHECK_FALSE(win.Model().showError);

    // Hero attacked exits immediately and clears snapshot.
    win.OnHeroAttacked();
    CHECK_FALSE(win.State().IsWatching());
    CHECK(win.State().LastError() == LiveEventError::HeroAttacked);
    CHECK(win.State().Status() == LiveWatchStatus::Ended);
    CHECK(win.Snapshot().actors.empty());
    CHECK(win.Snapshot().frameCount == 0);
    CHECK(win.Model().showError);

    // Re-open and lose main connection.
    REQUIRE(win.Open(LiveWatchOriginScene::InWorld, "s6-cs-1", "s6", true, true)
            == LiveEventError::None);
    win.OnMainConnectionLost();
    CHECK_FALSE(win.State().IsWatching());
    CHECK(win.State().LastError() == LiveEventError::MainConnectionLost);
    CHECK(win.Snapshot().actors.empty());
    CHECK(win.Model().showError);

    // Leave closes overlay and resets state to Idle.
    win.Close(LiveEventError::None);
    CHECK_FALSE(win.IsOpen());
    CHECK(win.State().Status() == LiveWatchStatus::Idle);
    CHECK(win.State().LastError() == LiveEventError::None);
    CHECK(win.Snapshot().mapId == -1);
}
