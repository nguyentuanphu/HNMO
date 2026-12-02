#include "stdafx.h"

#include "doctest.h"

#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"

using namespace GameLogic::SeasonNine;

namespace
{
constexpr const char* kValidSeasons = R"({
    "s6": true,
    "s9": true,
    "connect": { "s6": 44406, "s9": 44506, "arena": null }
})";

constexpr const char* kValidWebsiteS6 = R"({
    "updatedAt": "2026-12-02T00:00:00Z",
    "worlds": [{
        "worldId": "s6-1",
        "season": "s6",
        "seasonBadge": "S6",
        "nameEn": "Lorencia",
        "nameVi": "Lorencia",
        "isRunning": true,
        "isOpen": true,
        "experienceMultiplier": 10.0,
        "totalPlayers": 5,
        "totalCapacity": 100,
        "servers": [{ "id": 0, "isRunning": true }]
    }],
    "servers": [{
        "id": 0,
        "players": 5,
        "capacity": 100,
        "isRunning": true,
        "experienceRate": 10,
        "masterExperienceRate": 5,
        "maximumLevel": 400,
        "maximumMasterLevel": 200,
        "maximumPartySize": 5,
        "maximumCharactersPerAccount": 5
    }]
})";

constexpr const char* kValidWebsiteS9 = R"({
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
        "totalCapacity": 100,
        "servers": [{ "id": 0, "isRunning": true }]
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
})";
} // namespace

TEST_CASE("ParseSeasonsJson parses active S6, S9, boundary ports, and disabled realms [data][season]")
{
    const auto res = ParseSeasonsJson(kValidSeasons);
    CHECK(res.ok);
    CHECK(res.errorKind == RealmFailureKind::None);
    CHECK(CanDialRealm(res, RealmKey::SeasonSix));
    CHECK(CanDialRealm(res, RealmKey::SeasonNine));
    CHECK_FALSE(CanDialRealm(res, RealmKey::Arena));
    CHECK(res.s6.port == 44406);
    CHECK(res.s9.port == 44506);
    CHECK(res.arena.state == RealmState::Disabled);

    const auto boundaries = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "connect": { "s6": 1, "s9": 65535, "arena": false }
    })");
    CHECK(boundaries.ok);
    CHECK(boundaries.s6.port == 1);
    CHECK(boundaries.s9.port == 65535);
    CHECK(boundaries.arena.state == RealmState::Disabled);

    // Policy: s9:false with a valid connect.s9 port -> Disabled (non-dialable).
    const auto s9DisabledWithPort = ParseSeasonsJson(R"({
        "s6": true,
        "s9": false,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606 }
    })");
    CHECK(s9DisabledWithPort.ok);
    CHECK(s9DisabledWithPort.s9.state == RealmState::Disabled);
    CHECK_FALSE(CanDialRealm(s9DisabledWithPort, RealmKey::SeasonNine));
    CHECK(CanDialRealm(s9DisabledWithPort, RealmKey::Arena));
}

TEST_CASE("ParseSeasonsJson rejects missing, null, wrong-type, out-of-range, and duplicate ports [data][season]")
{
    const char* badCases[] = {
        "{not json",
        "{}",
        R"({"s6": null, "s9": true, "connect": {"s6": 44406, "s9": 44506, "arena": null}})",
        R"({"s6": true, "s9": null, "connect": {"s6": 44406, "s9": 44506, "arena": null}})",
        R"({"s6": "true", "s9": true, "connect": {"s6": 44406, "s9": 44506, "arena": null}})",
        R"({"s6": true, "s9": true, "arena": "yes", "connect": {"s6": 44406, "s9": 44506, "arena": null}})",
        R"({"s6": true, "s9": true})",
        R"({"s6": true, "s9": true, "connect": null})",
        R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 44506}})",
        R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": true, "arena": null}})",
        R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": "44506", "arena": null}})",
        R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 44506.5, "arena": null}})",
        R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 0, "arena": null}})",
        R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": -1, "arena": null}})",
        R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 65536, "arena": null}})",
        R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 999999999999, "arena": null}})",
    };

    for (const char* payload : badCases)
    {
        const auto res = ParseSeasonsJson(payload);
        CHECK_FALSE(res.ok);
        CHECK(res.errorKind != RealmFailureKind::None);
        CHECK_FALSE(CanDialRealm(res, RealmKey::SeasonSix));
        CHECK_FALSE(CanDialRealm(res, RealmKey::SeasonNine));
    }

    // Overall discovery failing while one observation is Active must never allow CanDialRealm.
    const auto partialFail = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "connect": { "s6": 44406, "s9": 0, "arena": null }
    })");
    CHECK_FALSE(partialFail.ok);
    CHECK(partialFail.s6.state == RealmState::Active);
    CHECK_FALSE(CanDialRealm(partialFail, RealmKey::SeasonSix));

    // Duplicate port against explicit effective S6 port.
    const auto dupConfiguredS6 = ParseSeasonsJson(R"({
        "s6": false,
        "s9": true,
        "connect": { "s6": null, "s9": 44407, "arena": null }
    })", 44407);
    CHECK_FALSE(dupConfiguredS6.ok);
    CHECK(dupConfiguredS6.errorKind == RealmFailureKind::DuplicatePort);
}

TEST_CASE("ParseWebsiteDataJson validates schema, types, explicit IDs, duplicates, and cross-links [data][season]")
{
    const auto s6 = ParseWebsiteDataJson(kValidWebsiteS6);
    const auto s9 = ParseWebsiteDataJson(kValidWebsiteS9);
    CHECK(s6.ok);
    CHECK(s9.ok);
    CHECK(FindWorldSeasonForServerId(s6, 0) == std::optional<std::string>("s6"));
    CHECK(FindWorldSeasonForServerId(s9, 0) == std::optional<std::string>("s9"));

    // Empty world server array is valid; missing server returns nullopt.
    const auto emptyWorld = ParseWebsiteDataJson(R"({
        "updatedAt": "2026-12-02T00:00:00Z",
        "worlds": [{ "worldId": "s9-1", "season": "s9", "servers": [] }],
        "servers": []
    })");
    CHECK(emptyWorld.ok);
    CHECK_FALSE(FindWorldSeasonForServerId(emptyWorld, 0).has_value());

    const char* badWeb[] = {
        "{}",
        R"({"updatedAt": null, "worlds": [], "servers": []})",
        R"({"worlds": null, "servers": []})",
        R"({"worlds": [], "servers": null})",
        R"({"worlds": [123], "servers": []})",
        R"({"worlds": [{"worldId": "", "season": "s9", "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s12", "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "arena", "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": "bad"}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "isRunning": "yes", "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "totalPlayers": -1, "servers": []}], "servers": []})",
        // Missing id must not default to 0
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{}]}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}], "servers": [{}]})",
        // Negative / out-of-range id
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": -1}]}], "servers": [{"id": -1}]})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 65536}]}], "servers": [{"id": 65536}]})",
        // Duplicate worldId
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": []}, {"worldId": "s9-1", "season": "s9", "servers": []}], "servers": []})",
        // Duplicate server id inside same world
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}, {"id": 0}]}], "servers": [{"id": 0}]})",
        // Duplicate server id across worlds (same season)
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}, {"worldId": "s9-2", "season": "s9", "servers": [{"id": 0}]}], "servers": [{"id": 0}]})",
        // Duplicate top-level server id
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}], "servers": [{"id": 0}, {"id": 0}]})",
        // Orphan world server ref
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}], "servers": []})",
        // Server with no owner world
        R"({"worlds": [], "servers": [{"id": 0}]})",
        // Mismatch between top-level server worldId/season and owner
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}], "servers": [{"id": 0, "worldId": "other"}]})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}], "servers": [{"id": 0, "season": "s6"}]})",
    };

    for (const char* payload : badWeb)
    {
        const auto snap = ParseWebsiteDataJson(payload);
        CHECK_FALSE(snap.ok);
        CHECK(snap.errorKind != RealmFailureKind::None);
        CHECK_FALSE(snap.errorPath.empty());
        CHECK_FALSE(FindWorldSeasonForServerId(snap, 0).has_value());
    }
}

TEST_CASE("RefreshRealmMetadataWithFetcher fails closed on HTTP/parse errors and out-of-order completions [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();

    auto goodFetcher = [](const std::string& url, long) -> HttpFetchResult {
        if (url.find("/data/seasons.json") != std::string::npos)
            return {true, 200, RealmFailureKind::None, kValidSeasons};
        if (url.find("/website/data/s9") != std::string::npos)
            return {true, 200, RealmFailureKind::None, kValidWebsiteS9};
        return {true, 200, RealmFailureKind::None, kValidWebsiteS6};
    };

    // Positive S6 -> S9 -> S6 switch with fake dialer
    CHECK(RefreshRealmMetadataWithFetcher("127.0.0.1", 8080, RealmKey::SeasonNine, goodFetcher));
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK(RefreshRealmMetadataWithFetcher("127.0.0.1", 8080, RealmKey::SeasonNine, goodFetcher));
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
    CHECK(cache.CanDialGameServer(0));
    CHECK(cache.BeginServerConnectRequest(0));
    CHECK(cache.ConsumeValidPendingServerChoice());

    // Failure after success must revoke dial permission (old snapshot grants NO connection!)
    const struct { RealmFailureKind kind; long status; std::string body; } failures[] = {
        {RealmFailureKind::Timeout, 0, ""},
        {RealmFailureKind::Network, 0, ""},
        {RealmFailureKind::Http, 404, ""},
        {RealmFailureKind::Http, 503, ""},
        {RealmFailureKind::Redirect, 302, ""},
        {RealmFailureKind::BadJson, 200, ""},
        {RealmFailureKind::BadJson, 200, "<html>error</html>"},
        {RealmFailureKind::BadJson, 200, "{broken"},
    };
    for (const auto& f : failures)
    {
        auto failWeb = [&](const std::string& url, long) -> HttpFetchResult {
            if (url.find("/data/seasons.json") != std::string::npos)
                return {true, 200, RealmFailureKind::None, kValidSeasons};
            return {f.status == 200, f.status, f.kind, f.body};
        };
        RealmFailureKind outKind = RealmFailureKind::None;
        CHECK_FALSE(RefreshRealmMetadataWithFetcher("127.0.0.1", 8080, RealmKey::SeasonNine, failWeb, 0, &outKind));
        CHECK_FALSE(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
        CHECK_FALSE(cache.CanDialGameServer(0));
        CHECK_FALSE(cache.BeginServerConnectRequest(0));
    }

    // Recovery after failure
    CHECK(RefreshRealmMetadataWithFetcher("127.0.0.1", 8080, RealmKey::SeasonNine, goodFetcher));
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));

    // Stale/reverse-order refresh token must not overwrite or clear newer result
    const uint64_t gen1 = cache.Generation();
    const uint64_t order1 = cache.BeginRefresh(RealmKey::SeasonNine);
    const uint64_t order2 = cache.BeginRefresh(RealmKey::SeasonNine);
    const auto disc = ParseSeasonsJson(kValidSeasons);
    const auto snapS9 = ParseWebsiteDataJson(kValidWebsiteS9);
    CHECK(cache.CommitRefreshIfCurrent(order2, gen1, RealmKey::SeasonNine, disc, snapS9));
    CHECK_FALSE(cache.CommitRefreshIfCurrent(order1, gen1, RealmKey::SeasonNine, disc, snapS9));
    cache.FailRefreshIfCurrent(order1, gen1, RealmKey::SeasonNine, nullptr);
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));

    // Late ReceiveServerConnect callback after realm switch must be rejected
    CHECK(cache.BeginServerConnectRequest(0));
    cache.SwitchRealm(RealmKey::SeasonSix, 44406);
    CHECK_FALSE(cache.ConsumeValidPendingServerChoice());
    CHECK(RefreshRealmMetadataWithFetcher("127.0.0.1", 8080, RealmKey::SeasonSix, goodFetcher));
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonSix));
    CHECK(cache.CanDialGameServer(0));

    // Classic S6 direct compatibility when discovery was never run
    cache.ClearAll();
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonSix));
    CHECK(cache.CanDialGameServer(0));
}
