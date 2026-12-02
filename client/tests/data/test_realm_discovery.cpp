#include "stdafx.h"

#include "doctest.h"

#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"

using namespace GameLogic::SeasonNine;

TEST_CASE("ParseSeasonsJson parses active S6, S9 and disabled Arena [data][season]")
{
    const auto res = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": null }
    })");

    CHECK(res.ok);
    CHECK(res.s6.state == RealmState::Active);
    CHECK(res.s6.port == 44406);
    CHECK(res.s9.state == RealmState::Active);
    CHECK(res.s9.port == 44506);
    CHECK(res.arena.state == RealmState::Disabled);
}

TEST_CASE("ParseSeasonsJson marks S9 disabled when s9 flag is false [data][season]")
{
    const auto res = ParseSeasonsJson(R"({
        "s6": true,
        "s9": false,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606 }
    })");

    CHECK(res.ok);
    CHECK(res.s6.state == RealmState::Active);
    CHECK(res.s9.state == RealmState::Disabled);
    CHECK(res.arena.state == RealmState::Active);
    CHECK(res.arena.port == 44606);
}

TEST_CASE("ParseSeasonsJson rejects invalid JSON, missing connect, bad ports, and duplicate ports [data][season]")
{
    {
        const auto badJson = ParseSeasonsJson("{not json");
        CHECK_FALSE(badJson.ok);
        CHECK(badJson.errorKind == RealmFailureKind::BadJson);
        CHECK(badJson.s9.state == RealmState::Unknown);
    }
    {
        const auto noConnect = ParseSeasonsJson(R"({"s6": true, "s9": true})");
        CHECK_FALSE(noConnect.ok);
        CHECK(noConnect.errorKind == RealmFailureKind::BadSchema);
        CHECK(noConnect.s9.reason == RealmFailureKind::BadSchema);
    }
    {
        const auto badPort = ParseSeasonsJson(R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 70000}})");
        CHECK_FALSE(badPort.ok);
        CHECK(badPort.errorKind == RealmFailureKind::BadPort);
        CHECK(badPort.s9.state == RealmState::Unknown);
        CHECK(badPort.s9.reason == RealmFailureKind::BadPort);
    }
    {
        const auto dupPort = ParseSeasonsJson(R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 44406}})");
        CHECK_FALSE(dupPort.ok);
        CHECK(dupPort.errorKind == RealmFailureKind::DuplicatePort);
        CHECK(dupPort.s6.state == RealmState::Unknown);
        CHECK(dupPort.s9.state == RealmState::Unknown);
        CHECK(dupPort.s9.reason == RealmFailureKind::DuplicatePort);
    }
}

TEST_CASE("ParseWebsiteDataJson parses /website/data and /website/data/s9 snapshots [data][season]")
{
    const auto s9 = ParseWebsiteDataJson(R"({
        "updatedAt": "2026-12-02T00:00:00Z",
        "worlds": [{
            "worldId": "s9-1",
            "season": "s9",
            "seasonBadge": "S9",
            "nameEn": "Aurora",
            "nameVi": "Bình minh",
            "isRunning": true,
            "isOpen": true,
            "experienceMultiplier": 10.0,
            "totalPlayers": 12,
            "totalCapacity": 100
        }],
        "servers": [{
            "id": 0,
            "players": 12,
            "capacity": 100,
            "isRunning": true,
            "experienceRate": 10,
            "masterExperienceRate": 5,
            "maximumLevel": 400,
            "maximumMasterLevel": 200,
            "maximumPartySize": 5,
            "maximumCharactersPerAccount": 5
        }]
    })");

    REQUIRE(s9.ok);
    REQUIRE(s9.worlds.size() == 1);
    CHECK(s9.worlds[0].season == "s9");
    CHECK(s9.worlds[0].nameEn == "Aurora");
    CHECK(s9.worlds[0].isRunning);
    REQUIRE(s9.servers.size() == 1);
    CHECK(s9.servers[0].id == 0);
    CHECK(s9.servers[0].experienceRate == doctest::Approx(10.0));

    CHECK_FALSE(ParseWebsiteDataJson("invalid").ok);
}

TEST_CASE("RealmSessionCache clears website cache and SeasonNineClientState on realm switch [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);

    WebsiteDataSnapshot snap;
    snap.ok = true;
    cache.SetWebsiteData(RealmKey::SeasonNine, snap);
    REQUIRE(cache.GetWebsiteData(RealmKey::SeasonNine).has_value());

    const char* json = R"({"minimap":true})";
    std::vector<BYTE> pkt = {0xC2, 0x00, 0x00, 0xF5, 0x59};
    pkt.insert(pkt.end(), json, json + std::strlen(json));
    pkt[1] = static_cast<BYTE>((pkt.size() >> 8) & 0xFF);
    pkt[2] = static_cast<BYTE>(pkt.size() & 0xFF);
    REQUIRE(SeasonNineClientState::Instance().HandlePacket(pkt.data(), static_cast<int32_t>(pkt.size())));
    REQUIRE(SeasonNineClientState::Instance().IsSeasonNineRealm());

    cache.SwitchRealm(RealmKey::SeasonSix, 44406);
    CHECK(cache.ActiveRealm() == RealmKey::SeasonSix);
    CHECK(cache.ActiveConnectPort() == 44406);
    CHECK_FALSE(cache.GetWebsiteData(RealmKey::SeasonNine).has_value());
    CHECK_FALSE(SeasonNineClientState::Instance().IsSeasonNineRealm());
}

TEST_CASE("BuildWebBaseUrl and SeasonNineClientState CashShopEnabled gate [data][season]")
{
    CHECK(BuildWebBaseUrl("127.0.0.1", 8080) == "http://127.0.0.1:8080");
    CHECK(BuildWebBaseUrl("", 0) == "http://localhost:8080");

    auto& s9 = SeasonNineClientState::Instance();
    s9.Reset();
    CHECK(s9.CashShopEnabled());

    const char* json = R"({"minimap":false,"cashShop":false})";
    std::vector<BYTE> pkt = {0xC2, 0x00, 0x00, 0xF5, 0x59};
    pkt.insert(pkt.end(), json, json + std::strlen(json));
    pkt[1] = static_cast<BYTE>((pkt.size() >> 8) & 0xFF);
    pkt[2] = static_cast<BYTE>(pkt.size() & 0xFF);
    REQUIRE(s9.HandlePacket(pkt.data(), static_cast<int32_t>(pkt.size())));
    CHECK(s9.IsSeasonNineRealm());
    CHECK_FALSE(s9.MinimapMarkersEnabled());
    CHECK_FALSE(s9.CashShopEnabled());

    s9.Reset();
    CHECK(s9.CashShopEnabled());
}

TEST_CASE("S6.3 -> S9 -> S6.3 switch drops stale callbacks by generation and rejects duplicate IDs [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    const uint64_t genS6 = cache.Generation();

    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    const uint64_t genS9 = cache.Generation();
    CHECK(genS9 > genS6);

    WebsiteDataSnapshot staleS6;
    staleS6.ok = true;
    CHECK_FALSE(cache.ApplyWebsiteDataIfCurrent(genS6, RealmKey::SeasonSix, staleS6));
    CHECK_FALSE(cache.GetWebsiteData(RealmKey::SeasonSix).has_value());

    WebsiteDataSnapshot freshS9;
    freshS9.ok = true;
    CHECK(cache.ApplyWebsiteDataIfCurrent(genS9, RealmKey::SeasonNine, freshS9));
    CHECK(cache.GetWebsiteData(RealmKey::SeasonNine).has_value());

    cache.SwitchRealm(RealmKey::SeasonSix, 44406);
    CHECK(cache.Generation() > genS9);
    CHECK_FALSE(cache.ApplyWebsiteDataIfCurrent(genS9, RealmKey::SeasonNine, freshS9));

    const auto dupServer = ParseWebsiteDataJson(R"({
        "servers": [{"id": 0}, {"id": 0}]
    })");
    CHECK_FALSE(dupServer.ok);

    const auto dupWorld = ParseWebsiteDataJson(R"({
        "worlds": [{"worldId": "w1"}, {"worldId": "w1"}]
    })");
    CHECK_FALSE(dupWorld.ok);
}

TEST_CASE("CanDialRealm blocks unknown/disabled and FindWorldSeasonForServerId matches or detects conflicts [data][season]")
{
    const auto active = ParseSeasonsJson(R"({
        "s6": true, "s9": false,
        "connect": { "s6": 44406, "s9": 44506, "arena": null }
    })");
    CHECK(CanDialRealm(active, RealmKey::SeasonSix));
    CHECK_FALSE(CanDialRealm(active, RealmKey::SeasonNine));
    CHECK_FALSE(CanDialRealm(active, RealmKey::Arena));

    const auto unknown = ParseSeasonsJson("{bad");
    CHECK_FALSE(CanDialRealm(unknown, RealmKey::SeasonSix));
    CHECK_FALSE(CanDialRealm(unknown, RealmKey::SeasonNine));

    const auto worlds = ParseWebsiteDataJson(R"({
        "worlds": [
            {"worldId": "w-s6", "season": "s6", "servers": [{"id": 0}, {"id": 1}]},
            {"worldId": "w-s9", "season": "s9", "servers": [{"id": 7}]}
        ]
    })");
    REQUIRE(worlds.ok);
    CHECK(FindWorldSeasonForServerId(worlds, 0) == std::optional<std::string>("s6"));
    CHECK(FindWorldSeasonForServerId(worlds, 7) == std::optional<std::string>("s9"));
    CHECK_FALSE(FindWorldSeasonForServerId(worlds, 99).has_value());

    const auto conflict = ParseWebsiteDataJson(R"({
        "worlds": [
            {"worldId": "w-s6", "season": "s6", "servers": [{"id": 5}]},
            {"worldId": "w-s9", "season": "s9", "servers": [{"id": 5}]}
        ]
    })");
    REQUIRE(conflict.ok);
    CHECK_FALSE(FindWorldSeasonForServerId(conflict, 5).has_value());
}
