// <copyright file="test_live_events_watch_process.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "doctest.h"

#include "UI/QoL/LiveEventsWatchProcess.h"

#include <string>
#include <vector>

using namespace UI::QoL;

TEST_CASE("SerializeWatchPipePayload and ParseWatchPipePayload roundtrip [ui][live-events]")
{
    WatchProcessConfig in;
    in.wsUrl = "wss://events.example.test/portal/live-events/spectate?realm=s6&roomId=bc-4-0";
    in.sessionCookie = "hnmo_session=super-secret-value";
    in.origin = "https://events.example.test";
    in.realm = "s6";
    in.roomId = "bc-4-0";
    in.mapId = 14;
    in.parentPid = 4242;

    const std::string line = SerializeWatchPipePayload(in);
    REQUIRE_FALSE(line.empty());
    CHECK(line.back() == '\n');
    CHECK(line.find('\n') == line.size() - 1);

    WatchProcessConfig out;
    REQUIRE(ParseWatchPipePayload(line, out));
    CHECK(out.wsUrl == in.wsUrl);
    CHECK(out.sessionCookie == in.sessionCookie);
    CHECK(out.origin == in.origin);
    CHECK(out.realm == in.realm);
    CHECK(out.roomId == in.roomId);
    CHECK(out.mapId == in.mapId);
    CHECK(out.parentPid == in.parentPid);

    // Also supports plain ws://
    in.wsUrl = "ws://127.0.0.1:8080/portal/live-events/spectate?roomId=dv-1";
    in.roomId = "dv-1";
    in.mapId = 9;
    REQUIRE(ParseWatchPipePayload(SerializeWatchPipePayload(in), out));
    CHECK(out.wsUrl == in.wsUrl);
    CHECK(out.roomId == in.roomId);
    CHECK(out.mapId == 9);
}

TEST_CASE("ParseWatchPipePayload rejects invalid URLs, missing secrets, and bad JSON [ui][live-events]")
{
    WatchProcessConfig out;

    CHECK_FALSE(ParseWatchPipePayload("", out));
    CHECK_FALSE(ParseWatchPipePayload("not json at all\n", out));
    CHECK_FALSE(ParseWatchPipePayload("[]\n", out));

    // Non-ws/wss schemes rejected
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"https://example.test/ws","sessionCookie":"c=1","roomId":"r1","mapId":1,"parentPid":10})",
        out));
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"http://example.test/ws","sessionCookie":"c=1","roomId":"r1","mapId":1,"parentPid":10})",
        out));
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"ws://","sessionCookie":"c=1","roomId":"r1","mapId":1,"parentPid":10})",
        out));

    // Missing or empty sessionCookie
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"wss://example.test/ws","roomId":"r1","mapId":1,"parentPid":10})",
        out));
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"wss://example.test/ws","sessionCookie":"","roomId":"r1","mapId":1,"parentPid":10})",
        out));

    // Missing or empty roomId
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"wss://example.test/ws","sessionCookie":"c=1","mapId":1,"parentPid":10})",
        out));
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"wss://example.test/ws","sessionCookie":"c=1","roomId":"","mapId":1,"parentPid":10})",
        out));

    // Invalid mapId or parentPid
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"wss://example.test/ws","sessionCookie":"c=1","roomId":"r1","mapId":-1,"parentPid":10})",
        out));
    CHECK_FALSE(ParseWatchPipePayload(
        R"({"wsUrl":"wss://example.test/ws","sessionCookie":"c=1","roomId":"r1","mapId":1,"parentPid":0})",
        out));
}

TEST_CASE("WipeWatchSecret zeroes and empties buffer [ui][live-events]")
{
    std::string secret = "hnmo_session=abcdef0123456789";
    WipeWatchSecret(secret);
    CHECK(secret.empty());
    CHECK(secret.size() == 0);

    // Wiping an already-empty string is safe.
    WipeWatchSecret(secret);
    CHECK(secret.empty());
}

TEST_CASE("BuildWatchChildArgs contains only --watch [ui][live-events]")
{
    const std::vector<std::string> args = BuildWatchChildArgs();
    REQUIRE(args.size() == 1);
    CHECK(args[0] == "--watch");
}
