// <copyright file="test_live_events_3d.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "doctest.h"

#include "UI/QoL/LiveEvents3dState.h"

using namespace UI::QoL;

TEST_CASE("LiveEvents3dState enforces safe-zone, character-select, and feature gates [ui][live-events]")
{
    LiveEvents3dState state;
    LiveEventRoom room;
    room.roomId = "bc-4-0";
    room.realm = "s6";
    room.eventKind = "BloodCastle";
    room.mapId = 14;
    room.mapName = "Blood Castle";
    room.mapNameVi = "Huyết Lâu";

    CHECK(state.TryEnterWatch({false, LiveWatchOriginScene::CharacterSelect, false}, room)
          == LiveEventError::FeatureDisabled);
    CHECK_FALSE(state.IsWatching());

    CHECK(state.TryEnterWatch({true, LiveWatchOriginScene::InWorld, false}, room)
          == LiveEventError::UnsafeZone);
    CHECK_FALSE(state.IsWatching());

    CHECK(state.TryEnterWatch({true, LiveWatchOriginScene::CharacterSelect, false}, room)
          == LiveEventError::None);
    CHECK(state.IsWatching());
    CHECK(state.OriginScene() == LiveWatchOriginScene::CharacterSelect);

    state.LeaveWatch();
    CHECK(state.Status() == LiveWatchStatus::Idle);

    CHECK(state.TryEnterWatch({true, LiveWatchOriginScene::InWorld, true}, room)
          == LiveEventError::None);
    CHECK(state.IsWatching());
    CHECK(state.OriginScene() == LiveWatchOriginScene::InWorld);
}

TEST_CASE("LiveEvents3dState returns immediately when attacked or disconnected [ui][live-events]")
{
    LiveEvents3dState state;
    LiveEventRoom room;
    room.roomId = "cs-0";
    room.isPvp = true;
    room.delaySeconds = 30;
    room.healthHidden = true;

    REQUIRE(state.TryEnterWatch({true, LiveWatchOriginScene::InWorld, true}, room) == LiveEventError::None);
    CHECK_FALSE(state.ShouldRenderHealthBars());
    state.OnHeroAttacked();
    CHECK_FALSE(state.IsWatching());
    CHECK(state.LastError() == LiveEventError::HeroAttacked);
    CHECK(state.Status() == LiveWatchStatus::Ended);

    REQUIRE(state.TryEnterWatch({true, LiveWatchOriginScene::InWorld, true}, room) == LiveEventError::None);
    state.OnMainConnectionLost();
    CHECK_FALSE(state.IsWatching());
    CHECK(state.LastError() == LiveEventError::MainConnectionLost);
}

TEST_CASE("LiveEvents3dState enforces strict read-only outbound guard [ui][live-events]")
{
    CHECK(LiveEvents3dState::IsAllowedOutboundText("{\"type\":\"ping\"}"));
    CHECK_FALSE(LiveEvents3dState::IsAllowedOutboundText("{\"type\":\"chat\",\"text\":\"hi\"}"));
    CHECK_FALSE(LiveEvents3dState::IsAllowedOutboundText("{\"type\":\"move\"}"));
    CHECK_FALSE(LiveEvents3dState::IsAllowedOutboundText(""));
    CHECK(LiveEvents3dState::ShouldPlaySound(5));
    CHECK_FALSE(LiveEvents3dState::ShouldPlaySound(0));
    CHECK(LiveEvents3dState::ShouldPlayMusic(3));
    CHECK_FALSE(LiveEvents3dState::ShouldPlayMusic(0));
}

TEST_CASE("LiveEvents3dState parses rooms, hello, meta, end, and badges [ui][live-events]")
{
    LiveEvents3dState state;
    bool enabled = false;
    const std::string roomsJson = R"({
        "enabled": true,
        "rooms": [
            {
                "roomId": "cs-1",
                "realm": "s6",
                "eventKind": "CastleSiege",
                "eventLevel": 0,
                "mapId": 30,
                "mapName": "Valley of Loren",
                "mapNameVi": "Thung lũng Loren",
                "isPvp": true,
                "delaySeconds": 30,
                "healthHidden": true,
                "viewerCount": 4
            }
        ]
    })";
    REQUIRE(state.ParseRoomsJson(roomsJson, enabled));
    CHECK(enabled);
    REQUIRE(state.Rooms().size() == 1);
    CHECK(state.Rooms()[0].isPvp);
    CHECK(state.Rooms()[0].delaySeconds == 30);
    CHECK(state.Rooms()[0].healthHidden);

    REQUIRE(state.TryEnterWatch({true, LiveWatchOriginScene::CharacterSelect, false}, state.Rooms()[0])
            == LiveEventError::None);
    REQUIRE(state.HandleStreamTextFrame(R"({"type":"hello","roomId":"cs-1","mapName":"Valley of Loren","mapNameVi":"Thung lũng Loren","isPvp":true,"delaySeconds":30,"healthHidden":true,"viewerCount":5})"));
    CHECK(state.Status() == LiveWatchStatus::Watching);

    REQUIRE(state.HandleStreamTextFrame(R"({"type":"meta","viewerCount":7})"));
    const auto overlayVi = state.BuildOverlayModel(true);
    CHECK(overlayVi.windowTitle == "Xem live Thung lũng Loren");
    CHECK(overlayVi.showDelayBadge);
    CHECK(overlayVi.delayBadge == "Độ trễ ~30s");
    CHECK(overlayVi.showHealthBadge);
    CHECK(overlayVi.healthBadge == "Ẩn máu/SD");
    CHECK(overlayVi.viewerLabel == "7 người xem");

    const auto overlayEn = state.BuildOverlayModel(false);
    CHECK(overlayEn.windowTitle == "Watch Valley of Loren live");
    CHECK(overlayEn.delayBadge == "~30s delay");
    CHECK(overlayEn.healthBadge == "HP/SD hidden");

    REQUIRE(state.HandleStreamTextFrame(R"({"type":"end","reason":"room_ended"})"));
    CHECK_FALSE(state.IsWatching());
    CHECK(state.LastError() == LiveEventError::RoomEnded);
}

TEST_CASE("LiveEvents3dState enforces room-list lookup and season prefix matching [ui][live-events]")
{
    LiveEvents3dState state;
    bool enabled = false;
    const std::string roomsJson = R"({
        "enabled": true,
        "rooms": [
            { "roomId": "s6-bloodcastle-4-0", "realm": "s6", "eventKind": "BloodCastle", "mapId": 14, "mapName": "Blood Castle", "mapNameVi": "Huyết Lâu" },
            { "roomId": "s9-bloodcastle-4-0", "realm": "s9", "eventKind": "BloodCastle", "mapId": 14, "mapName": "Blood Castle", "mapNameVi": "Huyết Lâu" }
        ]
    })";
    REQUIRE(state.ParseRoomsJson(roomsJson, enabled));
    CHECK(enabled);

    // Unlisted / forged room id is refused.
    CHECK(state.TryEnterRoomById({true, LiveWatchOriginScene::CharacterSelect, false}, "s6-forged-99", "s6")
          == LiveEventError::RoomNotFound);

    // Season 6 asking for Season 9 room is refused with wrong_season.
    CHECK(state.TryEnterRoomById({true, LiveWatchOriginScene::CharacterSelect, false}, "s9-bloodcastle-4-0", "s6")
          == LiveEventError::WrongSeason);
    CHECK(LiveEvents3dState::LocalizedError(LiveEventError::WrongSeason, true) == "Phòng này thuộc máy chủ mùa khác.");
    CHECK(LiveEvents3dState::LocalizedError(LiveEventError::WrongSeason, false) == "This event room belongs to a different season.");

    // Matching season + listed room id succeeds.
    CHECK(state.TryEnterRoomById({true, LiveWatchOriginScene::CharacterSelect, false}, "s6-bloodcastle-4-0", "s6")
          == LiveEventError::None);
    CHECK(state.IsWatching());
    CHECK(state.ActiveRoom()->roomId == "s6-bloodcastle-4-0");
}
