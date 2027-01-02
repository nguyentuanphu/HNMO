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

    const std::string& flag = args[0];
    CHECK(flag.find("cookie") == std::string::npos);
    CHECK(flag.find("session") == std::string::npos);
    CHECK(flag.find("token") == std::string::npos);
    CHECK(flag.find("ws://") == std::string::npos);
    CHECK(flag.find("wss://") == std::string::npos);
    CHECK(flag.find("connect") == std::string::npos);
    CHECK(flag.find("server") == std::string::npos);
    CHECK(flag.find("login") == std::string::npos);
    CHECK(flag.find("room") == std::string::npos);
    CHECK(flag.find("password") == std::string::npos);
}

TEST_CASE("WatchModePolicy forbids game entry whenever --watch is present [ui][live-events]")
{
    // Normal mode (no --watch)
    {
        const WatchModePolicy normal = EvaluateWatchModePolicy({});
        CHECK_FALSE(normal.isWatchMode);
        CHECK(normal.AllowsGameSocket);
        CHECK(normal.AllowsLogin);
        CHECK(normal.AllowsCharacterScene);
        CHECK_FALSE(ShouldEnterWatchMode({"--connect", "--server=127.0.0.1:44405"}));
        CHECK_FALSE(ShouldEnterWatchMode({"--watch-something"}));
        CHECK_FALSE(ShouldEnterWatchMode({"--server=--watch"}));
    }

    // Standalone --watch
    {
        const WatchModePolicy watch = EvaluateWatchModePolicy(BuildWatchChildArgs());
        CHECK(watch.isWatchMode);
        CHECK_FALSE(watch.AllowsGameSocket);
        CHECK_FALSE(watch.AllowsLogin);
        CHECK_FALSE(watch.AllowsCharacterScene);
    }

    // --watch combined with any game-connect / login / auto-remember flags
    const std::vector<std::vector<std::string>> adversarialArgs = {
        {"--watch", "--connect", "127.0.0.1", "44405"},
        {"--connect", "127.0.0.1:44405", "--watch"},
        {"--server=foo.example.test:44405", "--login", "--remember", "--watch"},
        {"--watch", "--server=foo", "--user=admin", "--pass=secret", "--autologin"},
        {"/u127.0.0.1", "/p44405", "--watch"},
    };
    for (const auto& args : adversarialArgs)
    {
        CHECK(ShouldEnterWatchMode(args));
        const WatchModePolicy policy = EvaluateWatchModePolicy(args);
        CHECK(policy.isWatchMode);
        CHECK_FALSE(policy.AllowsGameSocket);
        CHECK_FALSE(policy.AllowsLogin);
        CHECK_FALSE(policy.AllowsCharacterScene);
    }

    // Command-line splitting with quotes and extra whitespace
    {
        const auto parsed = SplitWatchCommandLine("  --connect   \"127.0.0.1:44405\"  \"--watch\"  --login  ");
        REQUIRE(parsed.size() == 4);
        CHECK(parsed[0] == "--connect");
        CHECK(parsed[1] == "127.0.0.1:44405");
        CHECK(parsed[2] == "--watch");
        CHECK(parsed[3] == "--login");
        const WatchModePolicy policy = EvaluateWatchModePolicy(parsed);
        CHECK(policy.isWatchMode);
        CHECK_FALSE(policy.AllowsGameSocket);
        CHECK_FALSE(policy.AllowsLogin);
        CHECK_FALSE(policy.AllowsCharacterScene);

        const auto nonMatch = SplitWatchCommandLine("--server=\"--watch\" --watch-mode");
        CHECK_FALSE(ShouldEnterWatchMode(nonMatch));

        const auto escapedQuote = SplitWatchCommandLine(R"("--flag=\"x" --watch)");
        REQUIRE(escapedQuote.size() == 2);
        CHECK(escapedQuote[0] == "--flag=\"x");
        CHECK(escapedQuote[1] == "--watch");
        CHECK(ShouldEnterWatchMode(escapedQuote));

        const auto winTrailingBackslash = SplitWatchCommandLine(R"("C:\Games\HNMO\\" --watch)");
        REQUIRE(winTrailingBackslash.size() == 2);
        CHECK(winTrailingBackslash[0] == R"(C:\Games\HNMO\)");
        CHECK(winTrailingBackslash[1] == "--watch");
        CHECK(ShouldEnterWatchMode(winTrailingBackslash));
    }
}

TEST_CASE("Empty or invalid watch pipe payload fails closed [ui][live-events]")
{
    WatchProcessConfig out;
    out.wsUrl = "wss://stale.example.test/ws";
    out.sessionCookie = "stale=1";
    out.roomId = "stale-room";
    out.mapId = 5;
    out.parentPid = 999;

    CHECK_FALSE(ParseWatchPipePayload("", out));
    CHECK_FALSE(ParseWatchPipePayload("   \r\n", out));
    CHECK_FALSE(ParseWatchPipePayload("{}\n", out));
    CHECK_FALSE(ParseWatchPipePayload(R"({"wsUrl":"","sessionCookie":"","roomId":"","mapId":-1,"parentPid":0})", out));

    // Original struct must not be overwritten with partial/invalid data.
    CHECK(out.wsUrl == "wss://stale.example.test/ws");
    CHECK(out.sessionCookie == "stale=1");
    CHECK(out.roomId == "stale-room");
    CHECK(out.mapId == 5);
    CHECK(out.parentPid == 999);
}
