// <copyright file="test_live_events_watch_window.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "App/stdafx.h"
#include "doctest.h"

#include "UI/QoL/LiveEventsPortalFetcher.h"
#include "UI/QoL/LiveEventsWatchWindow.h"

#include <chrono>
#include <cstdint>
#include <future>
#include <thread>
#include <vector>

using namespace UI::QoL;

TEST_CASE("CLiveEventsWatchWindow builds room list and spectator WebSocket URLs [ui][live-events]")
{
    CHECK(CLiveEventsWatchWindow::BuildRoomsUrl("") == "/portal/live-events/rooms");
    CHECK(CLiveEventsWatchWindow::BuildRoomsUrl("s6") == "/portal/live-events/rooms?realm=s6");
    CHECK(CLiveEventsWatchWindow::BuildRoomsUrl("s6.3") == "/portal/live-events/rooms?realm=s6.3");

    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("https://hnmo.example/", "s6", "s6-bc-4-0")
          == "wss://hnmo.example/portal/live-events/spectate?realm=s6&season=s6&roomId=s6-bc-4-0");
    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("http://localhost:8080", "s9", "s9-cs-0")
          == "ws://localhost:8080/portal/live-events/spectate?realm=s9&season=s9&roomId=s9-cs-0");
    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("wss://live.hnmo.example", "classic", "classic-ds-1")
          == "wss://live.hnmo.example/portal/live-events/spectate?realm=classic&season=classic&roomId=classic-ds-1");
    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("https://hnmo.example", "", "s6-bc-4-0")
          == "wss://hnmo.example/portal/live-events/spectate?roomId=s6-bc-4-0");
    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("https://hnmo.example", "s6", "")
          == "wss://hnmo.example/portal/live-events/spectate?realm=s6&season=s6");
    CHECK(CLiveEventsWatchWindow::BuildSpectateWsUrl("https://hnmo.example", "", "")
          == "wss://hnmo.example/portal/live-events/spectate");
}

TEST_CASE("CLiveEventsWatchWindow enforces strict read-only outbound guard [ui][live-events]")
{
    CHECK(CLiveEventsWatchWindow::IsAllowedOutboundText("{\"type\":\"ping\"}"));
    CHECK_FALSE(CLiveEventsWatchWindow::IsAllowedOutboundText("{\"type\":\"move\",\"x\":10,\"y\":20}"));
    CHECK_FALSE(CLiveEventsWatchWindow::IsAllowedOutboundText("{\"type\":\"chat\",\"text\":\"hi\"}"));
    CHECK_FALSE(CLiveEventsWatchWindow::IsAllowedOutboundText(""));
}

TEST_CASE("CLiveEventsWatchWindow handles Open, real stream contract, binary packets, HeroAttacked, MainConnectionLost, and Leave [ui][live-events]")
{
    auto& win = CLiveEventsWatchWindow::Instance();
    win.SetBinaryPacketSink({});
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
    CHECK(win.Snapshot().packetCount == 0);
    CHECK(win.Snapshot().followedObjectId == -1);
    CHECK(win.Model().showError);

    // Hello switches to watching.
    REQUIRE(win.HandleStreamTextFrame(R"({"type":"hello","roomId":"s6-cs-1","realm":"s6","mapId":30,"mapName":"Valley of Loren","isPvp":true,"delaySeconds":30,"healthHidden":true,"viewerCount":5})"));
    CHECK(win.State().Status() == LiveWatchStatus::Watching);
    CHECK(win.Model().showDelayBadge);
    CHECK(win.Model().showHealthBadge);
    CHECK(win.Model().showError); // Still waiting for first binary packet.

    // Placeholder "frame" / "snapshot" JSON must be rejected.
    CHECK_FALSE(win.HandleStreamTextFrame(R"({"type":"frame","mapId":30,"actors":[{"id":"a1","name":"HeroA","x":120.5,"y":90.25,"hpPercent":75,"visible":true}]})"));
    CHECK_FALSE(win.HandleStreamTextFrame(R"({"type":"snapshot","mapId":30})"));
    CHECK(win.Snapshot().packetCount == 0);

    // Real "map" and "character" messages update followed object/position and mapId.
    REQUIRE(win.HandleStreamTextFrame(R"({"type":"map","mapId":31,"objectId":1001,"x":120,"y":90})"));
    CHECK(win.Snapshot().mapId == 31);
    CHECK(win.Snapshot().followedObjectId == 1001);
    CHECK(win.Snapshot().followedX == 120);
    CHECK(win.Snapshot().followedY == 90);
    CHECK(win.Snapshot().actors.empty());

    REQUIRE(win.HandleStreamTextFrame(R"({"type":"character","objectId":1002,"x":135,"y":98})"));
    CHECK(win.Snapshot().followedObjectId == 1002);
    CHECK(win.Snapshot().followedX == 135);
    CHECK(win.Snapshot().followedY == 98);

    // Binary packet handling & C1->C3 normalization (0x19, 0x1E).
    std::vector<std::vector<std::uint8_t>> delivered;
    win.SetBinaryPacketSink([&delivered](const std::uint8_t* data, std::size_t size) {
        delivered.emplace_back(data, data + size);
    });

    // Reject null, short, and invalid header packets.
    CHECK_FALSE(win.HandleBinaryPacket(nullptr, 4));
    const std::uint8_t shortPkt[2] = {0xC1, 0x02};
    CHECK_FALSE(win.HandleBinaryPacket(shortPkt, sizeof(shortPkt)));
    const std::uint8_t badHeader[3] = {0xAA, 0x03, 0x10};
    CHECK_FALSE(win.HandleBinaryPacket(badHeader, sizeof(badHeader)));
    CHECK(win.Snapshot().packetCount == 0);
    CHECK(delivered.empty());

    // First valid packet clears waiting status error.
    const std::uint8_t c1Code19[4] = {0xC1, 0x04, 0x19, 0x01};
    REQUIRE(win.HandleBinaryPacket(c1Code19, sizeof(c1Code19)));
    CHECK(win.Snapshot().packetCount == 1);
    CHECK_FALSE(win.Model().showError);
    REQUIRE(delivered.size() == 1);
    CHECK(delivered[0][0] == 0xC3);
    CHECK(delivered[0][2] == 0x19);

    const std::uint8_t c1Code1E[4] = {0xC1, 0x04, 0x1E, 0x02};
    REQUIRE(win.HandleBinaryPacket(c1Code1E, sizeof(c1Code1E)));
    CHECK(win.Snapshot().packetCount == 2);
    REQUIRE(delivered.size() == 2);
    CHECK(delivered[1][0] == 0xC3);
    CHECK(delivered[1][2] == 0x1E);

    const std::uint8_t c1Other[4] = {0xC1, 0x04, 0x10, 0x03};
    REQUIRE(win.HandleBinaryPacket(c1Other, sizeof(c1Other)));
    CHECK(win.Snapshot().packetCount == 3);
    REQUIRE(delivered.size() == 3);
    CHECK(delivered[2][0] == 0xC1);
    CHECK(delivered[2][2] == 0x10);

    // "end" message transitions to Ended and clears snapshot.
    REQUIRE(win.HandleStreamTextFrame(R"({"type":"end","reason":"room_ended"})"));
    CHECK(win.State().Status() == LiveWatchStatus::Ended);
    CHECK(win.Snapshot().mapId == -1);
    CHECK(win.Snapshot().packetCount == 0);
    CHECK(win.Snapshot().followedObjectId == -1);
    CHECK(win.Snapshot().followedX == 0);
    CHECK(win.Snapshot().followedY == 0);
    CHECK(win.Snapshot().actors.empty());

    // Re-open, receive packet, then hero attacked and died show notice lines only without closing.
    REQUIRE(win.Open(LiveWatchOriginScene::CharacterSelect, "s6-cs-1", "s6")
            == LiveEventError::None);
    REQUIRE(win.HandleBinaryPacket(c1Other, sizeof(c1Other)));
    REQUIRE(win.Snapshot().packetCount == 1);
    win.OnHeroAttacked();
    CHECK(win.IsOpen());
    CHECK(win.State().IsWatching());
    CHECK(win.State().LastError() == LiveEventError::None);
    CHECK(win.Snapshot().packetCount == 1);
    CHECK(win.Model().showError);
    CHECK((win.Model().statusMessage == "Your character is under attack."
           || win.Model().statusMessage == "Nhân vật của bạn đang bị tấn công."));

    win.OnHeroDied();
    CHECK(win.IsOpen());
    CHECK(win.State().IsWatching());
    CHECK(win.State().LastError() == LiveEventError::None);
    CHECK(win.Snapshot().packetCount == 1);
    CHECK(win.Model().showError);
    CHECK((win.Model().statusMessage == "Your character died."
           || win.Model().statusMessage == "Nhân vật của bạn đã gục ngã."));

    // Re-open and lose main connection.
    REQUIRE(win.Open(LiveWatchOriginScene::InWorld, "s6-cs-1", "s6", true, true)
            == LiveEventError::None);
    REQUIRE(win.HandleBinaryPacket(c1Other, sizeof(c1Other)));
    REQUIRE(win.Snapshot().packetCount == 1);
    win.OnMainConnectionLost();
    CHECK_FALSE(win.State().IsWatching());
    CHECK(win.State().LastError() == LiveEventError::MainConnectionLost);
    CHECK(win.Snapshot().actors.empty());
    CHECK(win.Snapshot().packetCount == 0);
    CHECK(win.Model().showError);

    // Leave closes overlay and resets state to Idle.
    win.Close(LiveEventError::None);
    win.SetBinaryPacketSink({});
    CHECK_FALSE(win.IsOpen());
    CHECK(win.State().Status() == LiveWatchStatus::Idle);
    CHECK(win.State().LastError() == LiveEventError::None);
    CHECK(win.Snapshot().mapId == -1);
    CHECK(win.Snapshot().packetCount == 0);
}

TEST_CASE("LiveEvents3dState parses serverId, matches rooms, tracks featureEnabled, and clears rooms [ui][live-events]")
{
    LiveEvents3dState state;
    CHECK_FALSE(state.IsFeatureEnabled());
    CHECK(state.Rooms().empty());

    bool enabled = false;
    const std::string roomsJson = R"({
        "enabled": true,
        "rooms": [
            {
                "roomId": "s6-bc-4-srv1",
                "realm": "s6",
                "eventKind": "BloodCastle",
                "eventLevel": 4,
                "serverId": 1,
                "mapId": 14,
                "mapName": "Blood Castle 4"
            },
            {
                "roomId": "s6-ds-2-any",
                "realm": "s6",
                "eventKind": "DevilSquare",
                "eventLevel": 2,
                "mapId": 9,
                "mapName": "Devil Square 2"
            }
        ]
    })";
    REQUIRE(state.ParseRoomsJson(roomsJson, enabled));
    CHECK(enabled);
    CHECK(state.IsFeatureEnabled());
    REQUIRE(state.Rooms().size() == 2);
    REQUIRE(state.Rooms()[0].serverId.has_value());
    CHECK(*state.Rooms()[0].serverId == 1);
    CHECK_FALSE(state.Rooms()[1].serverId.has_value());

    // Exact kind/level + matching serverId.
    const auto* m1 = state.MatchRoom("BloodCastle", 4, 1);
    REQUIRE(m1 != nullptr);
    CHECK(m1->roomId == "s6-bc-4-srv1");

    // Mismatching serverId fails to match.
    CHECK(state.MatchRoom("BloodCastle", 4, 2) == nullptr);

    // Omitted query serverId matches room with serverId.
    const auto* m2 = state.MatchRoom("BloodCastle", 4);
    REQUIRE(m2 != nullptr);
    CHECK(m2->roomId == "s6-bc-4-srv1");

    // Room without serverId matches even when query specifies serverId.
    const auto* m3 = state.MatchRoom("DevilSquare", 2, 7);
    REQUIRE(m3 != nullptr);
    CHECK(m3->roomId == "s6-ds-2-any");

    // Mismatching kind or level returns nullptr.
    CHECK(state.MatchRoom("BloodCastle", 5, 1) == nullptr);
    CHECK(state.MatchRoom("ChaosCastle", 4, 1) == nullptr);

    // ClearRooms resets both list and feature flag.
    state.ClearRooms();
    CHECK(state.Rooms().empty());
    CHECK_FALSE(state.IsFeatureEnabled());
    CHECK(state.MatchRoom("BloodCastle", 4, 1) == nullptr);

    // Disabled payload sets IsFeatureEnabled() to false.
    enabled = true;
    REQUIRE(state.ParseRoomsJson(R"({"enabled": false, "rooms": []})", enabled));
    CHECK_FALSE(enabled);
    CHECK_FALSE(state.IsFeatureEnabled());
    CHECK(state.Rooms().empty());

    // Invalid JSON resets IsFeatureEnabled() to false.
    CHECK_FALSE(state.ParseRoomsJson("{not-json", enabled));
    CHECK_FALSE(state.IsFeatureEnabled());
}

TEST_CASE("LiveEventsPortalFetcher applies 200 rooms, clears on 403/500, and discards stale generations [ui][live-events]")
{
    auto& fetcher = GlobalLiveEventsPortalFetcher();
    auto& state = GlobalLiveEvents3dState();
    fetcher.CancelAndClear();
    fetcher.SetFetcher({});
    state.ClearRooms();

    auto waitForApply = [&fetcher]() {
        for (int i = 0; i < 200; ++i)
        {
            if (fetcher.ApplyPendingResult())
                return true;
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
        return false;
    };

    // 200 enabled -> rooms populated.
    std::string capturedRealm;
    fetcher.SetFetcher([&capturedRealm](std::string_view realm) -> LiveEventsRoomsFetchResponse {
        capturedRealm = std::string(realm);
        return {200, R"({
            "enabled": true,
            "rooms": [
                {
                    "roomId": "s6-bc-4-srv1",
                    "realm": "s6",
                    "eventKind": "BloodCastle",
                    "eventLevel": 4,
                    "serverId": 1,
                    "mapId": 14,
                    "mapName": "Blood Castle 4"
                }
            ]
        })"};
    });
    fetcher.RequestAsyncFetch("s6");
    REQUIRE(waitForApply());
    CHECK(capturedRealm == "s6");
    CHECK(state.IsFeatureEnabled());
    REQUIRE(state.Rooms().size() == 1);
    CHECK(state.MatchRoom("BloodCastle", 4, 1) != nullptr);

    // 403 -> rooms cleared.
    fetcher.SetFetcher([](std::string_view) -> LiveEventsRoomsFetchResponse {
        return {403, R"({"error":"unauthorized"})"};
    });
    fetcher.RequestAsyncFetch("s6");
    REQUIRE(waitForApply());
    CHECK_FALSE(state.IsFeatureEnabled());
    CHECK(state.Rooms().empty());

    // Re-populate, then 500 -> rooms cleared.
    fetcher.SetFetcher([](std::string_view) -> LiveEventsRoomsFetchResponse {
        return {200, R"({"enabled":true,"rooms":[{"roomId":"s6-ds-1","realm":"s6","eventKind":"DevilSquare","eventLevel":1,"mapId":9}]})"};
    });
    fetcher.RequestAsyncFetch("s6");
    REQUIRE(waitForApply());
    REQUIRE(state.Rooms().size() == 1);

    fetcher.SetFetcher([](std::string_view) -> LiveEventsRoomsFetchResponse {
        return {500, R"({"error":"internal"})"};
    });
    fetcher.RequestAsyncFetch("s6");
    REQUIRE(waitForApply());
    CHECK_FALSE(state.IsFeatureEnabled());
    CHECK(state.Rooms().empty());

    // Stale generation after CancelAndClear() is discarded.
    std::promise<void> started;
    std::promise<void> release;
    std::promise<void> finished;
    auto startedFuture = started.get_future();
    auto releaseFuture = release.get_future().share();
    auto finishedFuture = finished.get_future();

    fetcher.SetFetcher([&started, releaseFuture, &finished](std::string_view) -> LiveEventsRoomsFetchResponse {
        started.set_value();
        releaseFuture.wait();
        LiveEventsRoomsFetchResponse resp{
            200,
            R"({"enabled":true,"rooms":[{"roomId":"stale-room","realm":"s6","eventKind":"BloodCastle","eventLevel":1,"mapId":11}]})"};
        finished.set_value();
        return resp;
    });
    fetcher.RequestAsyncFetch("s6");
    REQUIRE(startedFuture.wait_for(std::chrono::seconds(2)) == std::future_status::ready);

    fetcher.CancelAndClear();
    release.set_value();
    REQUIRE(finishedFuture.wait_for(std::chrono::seconds(2)) == std::future_status::ready);
    std::this_thread::sleep_for(std::chrono::milliseconds(10));

    CHECK_FALSE(fetcher.ApplyPendingResult());
    CHECK_FALSE(state.IsFeatureEnabled());
    CHECK(state.Rooms().empty());

    fetcher.CancelAndClear();
    fetcher.SetFetcher({});
    state.ClearRooms();
}

TEST_CASE("ExtractSessionCookieFromHeader parses Set-Cookie headers strictly [ui][live-events]")
{
    CHECK(ExtractSessionCookieFromHeader("Set-Cookie: hnmo.website.session=tok_abc123; Path=/; HttpOnly; SameSite=Lax\r\n")
          == "tok_abc123");
    CHECK(ExtractSessionCookieFromHeader("set-cookie:   hnmo.website.session=xyz789\r\n") == "xyz789");
    CHECK(ExtractSessionCookieFromHeader("Set-Cookie: other.cookie=foo; Path=/") == "");
    CHECK(ExtractSessionCookieFromHeader("Set-Cookie: other.cookie=foo; Path=/", "other.cookie") == "foo");
    CHECK(ExtractSessionCookieFromHeader("Content-Type: application/json") == "");
    CHECK(ExtractSessionCookieFromHeader("Set-Cookie: hnmo.website.session=") == "");
    CHECK(ExtractSessionCookieFromHeader("Set-Cookie: hnmo.website.session") == "");
}

TEST_CASE("LiveEventsPortalFetcher HandleTicketPacket redeems, stores cookie in memory, and wipes on error or cancel [ui][live-events]")
{
    auto& fetcher = GlobalLiveEventsPortalFetcher();
    fetcher.CancelAndClear();
    fetcher.SetRedeemFetcher({});

    auto buildFrame = [](std::string_view json) {
        const std::size_t total = 5 + json.size();
        std::vector<std::uint8_t> pkt(total);
        pkt[0] = 0xC2;
        pkt[1] = static_cast<std::uint8_t>((total >> 8) & 0xFF);
        pkt[2] = static_cast<std::uint8_t>(total & 0xFF);
        pkt[3] = 0xF5;
        pkt[4] = 0x8C;
        for (std::size_t i = 0; i < json.size(); ++i)
        {
            pkt[5 + i] = static_cast<std::uint8_t>(json[i]);
        }
        return pkt;
    };

    auto waitForRedeem = [&fetcher]() {
        for (int i = 0; i < 200; ++i)
        {
            if (fetcher.ApplyPendingRedeemResult())
                return true;
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
        return false;
    };

    std::string gotLogin;
    std::string gotTicket;
    std::string gotServerId;
    std::string gotSeason;
    fetcher.SetRedeemFetcher([&](std::string_view login, std::string_view ticket, std::string_view serverId, std::string_view season)
                                 -> LiveEventsTicketRedeemResponse {
        gotLogin = std::string(login);
        gotTicket = std::string(ticket);
        gotServerId = std::string(serverId);
        gotSeason = std::string(season);
        return {200, R"({"ok":true})", "mem-only-session-cookie"};
    });

    const auto reqPkt = LiveEventsPortalFetcher::BuildTicketRequestPacket();
    CHECK(reqPkt[0] == 0xC1);
    CHECK(reqPkt[1] == 0x04);
    CHECK(reqPkt[2] == 0xF5);
    CHECK(reqPkt[3] == 0x8B);

    const auto okPkt = buildFrame(R"({"ok":true,"loginName":"hero1","ticket":"tkt-secret-1","serverId":"7","season":"s6","expiresInSeconds":60})");

    // Unsolicited F5 8C reply without BeginTicketRequest() must be ignored.
    CHECK_FALSE(fetcher.IsWaitingForTicket());
    CHECK_FALSE(fetcher.HandleTicketPacket(okPkt.data(), okPkt.size()));
    CHECK_FALSE(fetcher.HasSessionCookie());
    CHECK(gotTicket.empty());

    // After BeginTicketRequest(), first reply is accepted and clears IsWaitingForTicket().
    fetcher.BeginTicketRequest();
    CHECK(fetcher.IsWaitingForTicket());
    REQUIRE(fetcher.HandleTicketPacket(okPkt.data(), okPkt.size()));
    CHECK_FALSE(fetcher.IsWaitingForTicket());
    REQUIRE(waitForRedeem());
    CHECK(gotLogin == "hero1");
    CHECK(gotTicket == "tkt-secret-1");
    CHECK(gotServerId == "7");
    CHECK(gotSeason == "s6");
    CHECK(fetcher.HasSessionCookie());
    CHECK(fetcher.SessionCookie() == "mem-only-session-cookie");
    CHECK(fetcher.LastTicketError().empty());

    // A second unsolicited F5 8C reply without BeginTicketRequest() must be ignored.
    CHECK_FALSE(fetcher.HandleTicketPacket(okPkt.data(), okPkt.size()));

    // CancelAndClear clears both the pending request flag and the in-memory session cookie.
    fetcher.BeginTicketRequest();
    CHECK(fetcher.IsWaitingForTicket());
    fetcher.CancelAndClear();
    CHECK_FALSE(fetcher.IsWaitingForTicket());
    CHECK_FALSE(fetcher.HasSessionCookie());
    CHECK(fetcher.SessionCookie().empty());

    // Re-populate cookie, then server ok:false clears it and records refusal error code.
    fetcher.BeginTicketRequest();
    REQUIRE(fetcher.HandleTicketPacket(okPkt.data(), okPkt.size()));
    CHECK_FALSE(fetcher.IsWaitingForTicket());
    REQUIRE(waitForRedeem());
    REQUIRE(fetcher.HasSessionCookie());

    const auto disabledPkt = buildFrame(R"({"ok":false,"error":"disabled"})");
    fetcher.BeginTicketRequest();
    REQUIRE(fetcher.HandleTicketPacket(disabledPkt.data(), disabledPkt.size()));
    CHECK_FALSE(fetcher.IsWaitingForTicket());
    CHECK_FALSE(fetcher.HasSessionCookie());
    CHECK(fetcher.SessionCookie().empty());
    CHECK(fetcher.LastTicketError() == "disabled");

    // Re-populate cookie, then 401 from redeem endpoint clears it.
    fetcher.BeginTicketRequest();
    REQUIRE(fetcher.HandleTicketPacket(okPkt.data(), okPkt.size()));
    REQUIRE(waitForRedeem());
    REQUIRE(fetcher.HasSessionCookie());

    fetcher.SetRedeemFetcher([](std::string_view, std::string_view, std::string_view, std::string_view)
                                 -> LiveEventsTicketRedeemResponse {
        return {401, R"({"error":"unauthorized"})", ""};
    });
    fetcher.BeginTicketRequest();
    REQUIRE(fetcher.HandleTicketPacket(okPkt.data(), okPkt.size()));
    REQUIRE(waitForRedeem());
    CHECK_FALSE(fetcher.HasSessionCookie());
    CHECK(fetcher.SessionCookie().empty());
    CHECK(fetcher.LastTicketError() == "unauthorized");

    fetcher.CancelAndClear();
    fetcher.SetRedeemFetcher({});
}

TEST_CASE("LiveEventsPortalFetcher ticket timeout and 401 retry-once [ui][live-events]")
{
    auto& fetcher = GlobalLiveEventsPortalFetcher();
    fetcher.CancelAndClear();
    fetcher.SetRedeemFetcher({});

    auto buildFrame = [](std::string_view json) {
        const std::size_t total = 5 + json.size();
        std::vector<std::uint8_t> pkt(total);
        pkt[0] = 0xC2;
        pkt[1] = static_cast<std::uint8_t>((total >> 8) & 0xFF);
        pkt[2] = static_cast<std::uint8_t>(total & 0xFF);
        pkt[3] = 0xF5;
        pkt[4] = 0x8C;
        for (std::size_t i = 0; i < json.size(); ++i)
        {
            pkt[5 + i] = static_cast<std::uint8_t>(json[i]);
        }
        return pkt;
    };

    auto waitForRedeem = [&fetcher]() {
        for (int i = 0; i < 200; ++i)
        {
            if (fetcher.ApplyPendingRedeemResult())
                return true;
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
        return false;
    };

    // Ticket request times out after 10 seconds.
    const auto t0 = std::chrono::steady_clock::now();
    fetcher.BeginTicketRequest(t0);
    CHECK(fetcher.IsWaitingForTicket());
    CHECK_FALSE(fetcher.CheckTicketTimeout(t0 + std::chrono::seconds(9)));
    CHECK(fetcher.IsWaitingForTicket());
    CHECK(fetcher.CheckTicketTimeout(t0 + std::chrono::seconds(10)));
    CHECK_FALSE(fetcher.IsWaitingForTicket());
    CHECK(fetcher.LastTicketError() == "timeout");

    // First 401 wipes cookie and triggers one fresh ticket request (via sender callback); second 401 does not retry.
    int ticketRequestSentCount = 0;
    fetcher.SetTicketRequestSender([&ticketRequestSentCount]() { ++ticketRequestSentCount; });
    fetcher.SetRedeemFetcher([](std::string_view, std::string_view, std::string_view, std::string_view)
                                 -> LiveEventsTicketRedeemResponse {
        return {200, R"({"ok":true})", "initial-cookie"};
    });
    const auto okPkt = buildFrame(R"({"ok":true,"loginName":"hero1","ticket":"tkt-1","serverId":"1","season":"s6"})");
    fetcher.BeginTicketRequest();
    REQUIRE(fetcher.HandleTicketPacket(okPkt.data(), okPkt.size()));
    REQUIRE(waitForRedeem());
    REQUIRE(fetcher.HasSessionCookie());

    CHECK(fetcher.HandleHttpUnauthorized());
    CHECK_FALSE(fetcher.HasSessionCookie());
    CHECK(fetcher.IsWaitingForTicket());
    CHECK(ticketRequestSentCount == 1);

    // Second 401 before a successful 200 redeem must NOT retry again.
    CHECK_FALSE(fetcher.HandleHttpUnauthorized());
    CHECK(fetcher.LastTicketError() == "unauthorized");
    CHECK(ticketRequestSentCount == 1);

    // A successful 200 redeem clears the retry-once latch so a later 401 can retry once again.
    REQUIRE(fetcher.HandleTicketPacket(okPkt.data(), okPkt.size()));
    REQUIRE(waitForRedeem());
    REQUIRE(fetcher.HasSessionCookie());

    // HTTP 401 from rooms fetch invokes HandleHttpUnauthorized and triggers the sender callback.
    fetcher.SetFetcher([](std::string_view) -> LiveEventsRoomsFetchResponse {
        return {401, R"({"error":"unauthorized"})"};
    });
    fetcher.RequestAsyncFetch("s6");
    bool applied401 = false;
    for (int i = 0; i < 200; ++i)
    {
        if (fetcher.ApplyPendingResult())
        {
            applied401 = true;
            break;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(5));
    }
    REQUIRE(applied401);
    CHECK_FALSE(fetcher.HasSessionCookie());
    CHECK(fetcher.IsWaitingForTicket());
    CHECK(ticketRequestSentCount == 2);

    fetcher.CancelAndClear();
    fetcher.SetFetcher({});
    fetcher.SetRedeemFetcher({});
    fetcher.SetTicketRequestSender({});
}

TEST_CASE("LiveEvents3dState maps spectate_pool_full to CapReached and timeout EN/VI text [ui][live-events]")
{
    CHECK(LiveEvents3dState::ParseErrorCode("spectate_pool_full") == LiveEventError::CapReached);
    CHECK(LiveEvents3dState::ParseErrorCode("full") == LiveEventError::CapReached);
    CHECK(LiveEvents3dState::ParseErrorCode("timeout") == LiveEventError::Timeout);
    CHECK(LiveEvents3dState::ErrorCodeString(LiveEventError::Timeout) == "timeout");

    const std::string en = LiveEvents3dState::LocalizedError(LiveEventError::Timeout, false);
    const std::string vi = LiveEvents3dState::LocalizedError(LiveEventError::Timeout, true);
    CHECK_FALSE(en.empty());
    CHECK_FALSE(vi.empty());
    CHECK(en != LiveEvents3dState::LocalizedError(LiveEventError::InvalidPayload, false));
    CHECK(vi != LiveEvents3dState::LocalizedError(LiveEventError::InvalidPayload, true));
    CHECK(LiveEvents3dState::LocalizedError(LiveEventError::Disabled, true).find("server") != std::string::npos);
    CHECK(LiveEvents3dState::LocalizedError(LiveEventError::WrongSeason, true).find("server") != std::string::npos);
    CHECK(LiveEvents3dState::LocalizedError(LiveEventError::MainConnectionLost, true).find("server") != std::string::npos);

    auto& fetcher = GlobalLiveEventsPortalFetcher();
    fetcher.CancelAndClear();
    const auto t0 = std::chrono::steady_clock::now();
    fetcher.BeginTicketRequest(t0);
    REQUIRE(fetcher.CheckTicketTimeout(t0 + std::chrono::seconds(10)));
    REQUIRE(fetcher.LastTicketError() == "timeout");

    auto& win = CLiveEventsWatchWindow::Instance();
    win.Close(LiveEventError::None);
    win.UpdateFromState();
    CHECK(win.Model().showError);
    CHECK((win.Model().statusMessage == en || win.Model().statusMessage == vi));

    fetcher.CancelAndClear();
}
