#include "stdafx.h"

#include "doctest.h"

#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"

using namespace GameLogic::SeasonNine;

namespace
{
// The loopback dev endpoint (WebScheme=http on 127.0.0.1:8080): the fetchers below are fakes, nothing is requested.
MetadataEndpoint LoopbackDevEndpoint()
{
    MetadataEndpointSettings settings;
    settings.host = "127.0.0.1";
    settings.scheme = "http";
    settings.port = 8080;
    return ResolveMetadataEndpoint(settings);
}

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

struct FakeDialer
{
    int connectDials = 0;
    int gameDials = 0;
    int reconnectDials = 0;
    uint16_t lastPort = 0;

    bool DialConnect(RealmSessionCache& cache, RealmKey realm, uint16_t port)
    {
        if (!cache.CanDialConnectEndpoint(realm))
        {
            return false;
        }
        ++connectDials;
        lastPort = port;
        return true;
    }

    bool RequestAndDialGame(RealmSessionCache& cache, int serverId, uint16_t gamePort)
    {
        if (!cache.CanDialConnectEndpoint(cache.ActiveRealm()) || !cache.BeginServerConnectRequest(serverId))
        {
            return false;
        }
        if (!cache.ConsumeValidPendingServerChoice())
        {
            return false;
        }
        ++gameDials;
        lastPort = gamePort;
        return true;
    }

    bool DialReconnect(RealmSessionCache& cache, uint64_t cachedGen, uint16_t gamePort)
    {
        if (!cache.IsCurrentGeneration(cachedGen) || !cache.CanDialConnectEndpoint(cache.ActiveRealm()))
        {
            return false;
        }
        ++reconnectDials;
        lastPort = gamePort;
        return true;
    }
};
} // namespace

TEST_CASE("ParseSeasonsJson parses active S6, S9 and disabled Arena [data][season]")
{
    const auto res = ParseSeasonsJson(kValidSeasons);
    CHECK(res.ok);
    CHECK(res.errorKind == RealmFailureKind::None);
    CHECK(res.s6.state == RealmState::Active);
    CHECK(res.s6.port == 44406);
    CHECK(res.s9.state == RealmState::Active);
    CHECK(res.s9.port == 44506);
    CHECK(res.arena.state == RealmState::Disabled);
}

TEST_CASE("ParseSeasonsJson marks S9 disabled when s9 flag is false even with valid port [data][season]")
{
    const auto res = ParseSeasonsJson(R"({
        "s6": true,
        "s9": false,
        "arena": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606 }
    })");
    CHECK(res.ok);
    CHECK(res.s6.state == RealmState::Active);
    CHECK(res.s9.state == RealmState::Disabled);
    CHECK_FALSE(CanDialRealm(res, RealmKey::SeasonNine));
    CHECK(CanDialRealm(res, RealmKey::Arena));
    CHECK(res.arena.port == 44606);
}

TEST_CASE("ParseSeasonsJson accepts port boundaries 1 and 65535 [data][season]")
{
    const auto res = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "connect": { "s6": 1, "s9": 65535, "arena": false }
    })");
    CHECK(res.ok);
    CHECK(res.s6.port == 1);
    CHECK(res.s9.port == 65535);
    CHECK(res.arena.state == RealmState::Disabled);
}

TEST_CASE("ParseSeasonsJson rejects bad JSON, missing keys, null flags, wrong types, and out-of-range ports [data][season]")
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
    }
}

TEST_CASE("ParseSeasonsJson rejects duplicate ports including configured effective S6 port [data][season]")
{
    const auto dupActive = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "connect": { "s6": 44406, "s9": 44406, "arena": null }
    })");
    CHECK_FALSE(dupActive.ok);
    CHECK(dupActive.errorKind == RealmFailureKind::DuplicatePort);

    const auto dupConfiguredS6 = ParseSeasonsJson(R"({
        "s6": false,
        "s9": true,
        "connect": { "s6": null, "s9": 44407, "arena": null }
    })", 44407);
    CHECK_FALSE(dupConfiguredS6.ok);
    CHECK(dupConfiguredS6.errorKind == RealmFailureKind::DuplicatePort);
}

TEST_CASE("CanDialRealm returns false when discovery fails even if one observation is Active [data][season]")
{
    const auto partialFail = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "connect": { "s6": 44406, "s9": 0, "arena": null }
    })");
    CHECK_FALSE(partialFail.ok);
    CHECK(partialFail.s6.state == RealmState::Active);
    CHECK_FALSE(CanDialRealm(partialFail, RealmKey::SeasonSix));
    CHECK_FALSE(CanDialRealm(partialFail, RealmKey::SeasonNine));
}

TEST_CASE("ParseWebsiteDataJson parses valid S6 and S9 snapshots with explicit ID 0 [data][season]")
{
    const auto s6 = ParseWebsiteDataJson(kValidWebsiteS6);
    const auto s9 = ParseWebsiteDataJson(kValidWebsiteS9);
    CHECK(s6.ok);
    CHECK(s9.ok);
    CHECK(FindWorldSeasonForServerId(s6, 0) == std::optional<std::string>("s6"));
    CHECK(FindWorldSeasonForServerId(s9, 0) == std::optional<std::string>("s9"));
}

TEST_CASE("ParseWebsiteDataJson allows empty world server list and returns nullopt for missing ID [data][season]")
{
    const auto emptyWorld = ParseWebsiteDataJson(R"({
        "updatedAt": "2026-12-02T00:00:00Z",
        "worlds": [{ "worldId": "s9-1", "season": "s9", "servers": [] }],
        "servers": []
    })");
    CHECK(emptyWorld.ok);
    CHECK_FALSE(FindWorldSeasonForServerId(emptyWorld, 0).has_value());
}

TEST_CASE("ParseWebsiteDataJson rejects malformed schema, wrong types, duplicates, orphans, and mismatches [data][season]")
{
    const char* badWeb[] = {
        "{}",
        R"({"updatedAt": null, "worlds": [], "servers": []})",
        R"({"worlds": null, "servers": []})",
        R"({"worlds": [], "servers": null})",
        R"({"worlds": [123], "servers": []})",
        R"({"worlds": [{"worldId": "", "season": "s9", "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s12", "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": "bad"}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "isRunning": "yes", "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "totalPlayers": -1, "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{}]}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}], "servers": [{}]})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": -1}]}], "servers": [{"id": -1}]})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 65536}]}], "servers": [{"id": 65536}]})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": []}, {"worldId": "s9-1", "season": "s9", "servers": []}], "servers": []})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}, {"id": 0}]}], "servers": [{"id": 0}]})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}, {"worldId": "s9-2", "season": "s9", "servers": [{"id": 0}]}], "servers": [{"id": 0}]})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}], "servers": [{"id": 0}, {"id": 0}]})",
        R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}], "servers": []})",
        R"({"worlds": [], "servers": [{"id": 0}]})",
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

TEST_CASE("RealmSessionCache resets state and increments generation on S6.3 -> S9 -> S6.3 switch [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    const uint64_t gen0 = cache.Generation();
    cache.SetWebsiteData(RealmKey::SeasonSix, ParseWebsiteDataJson(kValidWebsiteS6));
    CHECK(cache.GetWebsiteData(RealmKey::SeasonSix).has_value());

    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK(cache.ActiveRealm() == RealmKey::SeasonNine);
    CHECK(cache.ActiveConnectPort() == 44506);
    CHECK(cache.Generation() > gen0);
    CHECK_FALSE(cache.GetWebsiteData(RealmKey::SeasonSix).has_value());

    const uint64_t genS9 = cache.Generation();
    cache.SwitchRealm(RealmKey::SeasonSix, 44406);
    CHECK(cache.ActiveRealm() == RealmKey::SeasonSix);
    CHECK(cache.ActiveConnectPort() == 44406);
    CHECK(cache.Generation() > genS9);
}

TEST_CASE("RealmSessionCache drops stale generation website metadata after realm switch [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    const uint64_t staleGen = cache.Generation();
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    const auto snapS6 = ParseWebsiteDataJson(kValidWebsiteS6);
    CHECK_FALSE(cache.ApplyWebsiteDataIfCurrent(staleGen, RealmKey::SeasonSix, snapS6));
    CHECK_FALSE(cache.GetWebsiteData(RealmKey::SeasonSix).has_value());
}

TEST_CASE("RefreshRealmMetadataWithFetcher revokes dial permission on HTTP/parse/redirect failures [data][season]")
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

    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonNine, goodFetcher));
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));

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
        CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonNine, failWeb, 0, &outKind));
        CHECK_FALSE(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
        CHECK_FALSE(cache.CanDialGameServer(0));
    }

    CHECK(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonNine, goodFetcher));
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
}

TEST_CASE("RefreshRealmMetadataWithFetcher ignores stale reverse-order refresh completions [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);

    const uint64_t gen1 = cache.Generation();
    const uint64_t order1 = cache.BeginRefresh(RealmKey::SeasonNine);
    const uint64_t order2 = cache.BeginRefresh(RealmKey::SeasonNine);
    const auto disc = ParseSeasonsJson(kValidSeasons);
    const auto snapS9 = ParseWebsiteDataJson(kValidWebsiteS9);

    CHECK(cache.CommitRefreshIfCurrent(order2, gen1, RealmKey::SeasonNine, disc, snapS9));
    CHECK_FALSE(cache.CommitRefreshIfCurrent(order1, gen1, RealmKey::SeasonNine, disc, snapS9));
    cache.FailRefreshIfCurrent(order1, gen1, RealmKey::SeasonNine, nullptr);
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
}

TEST_CASE("Fake dialer gates ConnectServer, GameServer, Reconnect, and late ReceiveServerConnect callbacks [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();

    // Classic S6 direct compatibility when discovery was never run
    FakeDialer dialer;
    CHECK(dialer.DialConnect(cache, RealmKey::SeasonSix, 44406));
    CHECK(dialer.RequestAndDialGame(cache, 0, 45901));

    // Switch to S9 and verify S9 -> S6.3 with late callback & reconnect gating
    auto goodFetcher = [](const std::string& url, long) -> HttpFetchResult {
        if (url.find("/data/seasons.json") != std::string::npos)
            return {true, 200, RealmFailureKind::None, kValidSeasons};
        if (url.find("/website/data/s9") != std::string::npos)
            return {true, 200, RealmFailureKind::None, kValidWebsiteS9};
        return {true, 200, RealmFailureKind::None, kValidWebsiteS6};
    };

    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonNine, goodFetcher));
    const uint64_t s9Gen = cache.Generation();
    CHECK(dialer.DialConnect(cache, RealmKey::SeasonNine, 44506));
    CHECK(dialer.RequestAndDialGame(cache, 0, 46001));
    CHECK(dialer.DialReconnect(cache, s9Gen, 46001));

    // Late ReceiveServerConnect callback after realm switch must open zero sockets
    CHECK(cache.BeginServerConnectRequest(0));
    cache.SwitchRealm(RealmKey::SeasonSix, 44406);
    CHECK_FALSE(cache.ConsumeValidPendingServerChoice());
    CHECK_FALSE(dialer.DialReconnect(cache, s9Gen, 46001));

    // Failed refresh after switch must block ConnectServer & GameServer dials
    auto failAll = [](const std::string&, long) -> HttpFetchResult {
        return {false, 503, RealmFailureKind::Http, ""};
    };
    const int prevConnects = dialer.connectDials;
    const int prevGames = dialer.gameDials;
    CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonSix, failAll));
    CHECK_FALSE(dialer.DialConnect(cache, RealmKey::SeasonSix, 44406));
    CHECK_FALSE(dialer.RequestAndDialGame(cache, 0, 45901));
    CHECK(dialer.connectDials == prevConnects);
    CHECK(dialer.gameDials == prevGames);
}

TEST_CASE("FindRealmOfConnectPort names the active realm of a connect port, none for others [data][season]")
{
    const auto res = ParseSeasonsJson(kValidSeasons);
    REQUIRE(res.ok);
    CHECK(FindRealmOfConnectPort(res, 44406) == RealmKey::SeasonSix);
    CHECK(FindRealmOfConnectPort(res, 44506) == RealmKey::SeasonNine);
    // An unknown port, no port, and a disabled realm's port leave the realm as it is.
    CHECK_FALSE(FindRealmOfConnectPort(res, 44407).has_value());
    CHECK_FALSE(FindRealmOfConnectPort(res, 0).has_value());
    SeasonsDiscoveryResult disabled = res;
    disabled.s9.state = RealmState::Disabled;
    CHECK_FALSE(FindRealmOfConnectPort(disabled, 44506).has_value());
    // Without a valid discovery the port tells nothing.
    SeasonsDiscoveryResult failed = res;
    failed.ok = false;
    CHECK_FALSE(FindRealmOfConnectPort(failed, 44506).has_value());
}

TEST_CASE("The connect port the client was started with makes its realm the active one, in all four realms [data][season]")
{
    const auto res = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "arena": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606, "classic": 44706 }
    })");
    REQUIRE(res.ok);

    auto& cache = RealmSessionCache::Instance();
    const std::vector<std::pair<uint16_t, RealmKey>> starts{
        {44506, RealmKey::SeasonNine},
        {44606, RealmKey::Arena},
        {44706, RealmKey::Classic},
        {44406, RealmKey::SeasonSix},
    };
    for (const auto& [port, realm] : starts)
    {
        // A fresh client believes in Season 6.3 until it has read the server's realms.
        cache.SwitchRealm(RealmKey::SeasonSix, 0);
        CHECK(ActivateRealmOfConnectPort(res, port) == port);
        CHECK(cache.ActiveRealm() == realm);
        CHECK(cache.ActiveConnectPort() == port);
        CHECK(cache.Discovery().ok);
    }

    // A port of no realm goes to the preferred realm and its port.
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK(ActivateRealmOfConnectPort(res, 44407) == 44406);
    CHECK(cache.ActiveRealm() == RealmKey::SeasonSix);

    // Without a valid discovery nothing changes.
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    SeasonsDiscoveryResult failed = res;
    failed.ok = false;
    CHECK(ActivateRealmOfConnectPort(failed, 44406) == 44406);
    CHECK(cache.ActiveRealm() == RealmKey::SeasonNine);

    cache.ClearAll();
}

TEST_CASE("Arena is supported on desktop only when active and fetches /website/data/arena [data][season]")
{
    CHECK(IsRealmSupportedOnDesktop(RealmKey::SeasonSix));
    CHECK(IsRealmSupportedOnDesktop(RealmKey::SeasonNine));
    CHECK(IsRealmSupportedOnDesktop(RealmKey::Arena));

    // Disabled Arena: only the S6.3 and S9 tabs, and port 44606 resolves to nothing.
    const auto disabledArena = ParseSeasonsJson(kValidSeasons);
    REQUIRE(disabledArena.ok);
    CHECK(RealmTabsToShow(disabledArena) == std::vector<RealmKey>{RealmKey::SeasonSix, RealmKey::SeasonNine});
    CHECK_FALSE(FindRealmOfConnectPort(disabledArena, 44606).has_value());

    // Active Arena: Arena tab is shown and its connect port resolves to RealmKey::Arena.
    const char* activeArenaSeasons = R"({
        "s6": true,
        "s9": true,
        "arena": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606 }
    })";
    const auto activeArena = ParseSeasonsJson(activeArenaSeasons);
    REQUIRE(activeArena.ok);
    REQUIRE(CanDialRealm(activeArena, RealmKey::Arena));
    CHECK(RealmTabsToShow(activeArena) ==
          std::vector<RealmKey>{RealmKey::SeasonSix, RealmKey::SeasonNine, RealmKey::Arena});
    CHECK(FindRealmOfConnectPort(activeArena, 44606) == RealmKey::Arena);
    CHECK(FindRealmOfConnectPort(activeArena, 44506) == RealmKey::SeasonNine);

    // Without a valid discovery there are no tabs at all.
    SeasonsDiscoveryResult failed = disabledArena;
    failed.ok = false;
    CHECK(RealmTabsToShow(failed).empty());

    // Omitting "arena" defaults Arena to Disabled even when a port is present.
    const auto omittedArena = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606 }
    })");
    REQUIRE(omittedArena.ok);
    CHECK(omittedArena.arena.state == RealmState::Disabled);
    CHECK_FALSE(CanDialRealm(omittedArena, RealmKey::Arena));

    // Refreshing Arena fetches /website/data/arena, verifies worlds.season == "arena", and makes Arena dialable.
    const char* validWebsiteArena = R"({
        "updatedAt": "2026-12-20T00:00:00Z",
        "worlds": [{
            "worldId": "arena-1",
            "season": "arena",
            "seasonBadge": "Arena",
            "nameEn": "Champions Arena",
            "nameVi": "Đấu trường Quán quân",
            "isRunning": true,
            "isOpen": true,
            "servers": [{ "id": 0, "isRunning": true }]
        }],
        "servers": [{ "id": 0, "isRunning": true }]
    })";
    bool sawArenaDataPath = false;
    auto arenaFetcher = [&](const std::string& url, long) -> HttpFetchResult {
        if (url.find("/data/seasons.json") != std::string::npos)
            return {true, 200, RealmFailureKind::None, activeArenaSeasons};
        if (url.find("/website/data/arena") != std::string::npos)
        {
            sawArenaDataPath = true;
            return {true, 200, RealmFailureKind::None, validWebsiteArena};
        }
        return {false, 404, RealmFailureKind::Http, ""};
    };

    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::Arena, 44606);
    CHECK(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::Arena, arenaFetcher));
    CHECK(sawArenaDataPath);
    CHECK(cache.ActiveRealm() == RealmKey::Arena);
    CHECK(cache.CanDialConnectEndpoint(RealmKey::Arena));
    CHECK(cache.CanDialGameServer(0));
    CHECK(cache.BeginServerConnectRequest(0));
    CHECK(cache.ConsumeValidPendingServerChoice());

    // Arena must reject S6 worlds returned under /website/data/arena.
    auto wrongSeasonFetcher = [&](const std::string& url, long) -> HttpFetchResult {
        if (url.find("/data/seasons.json") != std::string::npos)
            return {true, 200, RealmFailureKind::None, activeArenaSeasons};
        return {true, 200, RealmFailureKind::None, kValidWebsiteS6};
    };
    RealmFailureKind errKind = RealmFailureKind::None;
    std::string errPath;
    CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::Arena, wrongSeasonFetcher, 0, &errKind, &errPath));
    CHECK(errKind == RealmFailureKind::WrongTarget);
    CHECK(errPath == "worlds.season");
    cache.ClearAll();
}

TEST_CASE("FetchHostNameFromLauncherInfoWithFetcher resolves host title from launcher-info endpoint [data][season][u4]")
{
    std::string requestedUrl;
    auto okFetcher = [&requestedUrl](const std::string& url, long) -> HttpFetchResult {
        requestedUrl = url;
        return {true, 200, RealmFailureKind::None, R"({"serverId":"abc","name":"  Titan MU\r\n","status":"online"})"};
    };
    CHECK(FetchHostNameFromLauncherInfoWithFetcher(LoopbackDevEndpoint(), okFetcher) ==
          std::optional<std::string>("Titan MU"));
    CHECK(requestedUrl == "http://127.0.0.1:8080/api/website/launcher-info");

    auto failFetcher = [](const std::string&, long) -> HttpFetchResult {
        return {false, 404, RealmFailureKind::Http, ""};
    };
    CHECK_FALSE(FetchHostNameFromLauncherInfoWithFetcher(LoopbackDevEndpoint(), failFetcher).has_value());

    MetadataEndpoint badEndpoint{};
    badEndpoint.ok = false;
    int calls = 0;
    auto countingFetcher = [&calls](const std::string&, long) -> HttpFetchResult {
        ++calls;
        return {true, 200, RealmFailureKind::None, R"({"name":"Ignored"})"};
    };
    CHECK_FALSE(FetchHostNameFromLauncherInfoWithFetcher(badEndpoint, countingFetcher).has_value());
    CHECK(calls == 0);
}

TEST_CASE("S9-only discovery hides disabled S6 tab and prefers SeasonNine without dialing 44406 [data][season]")
{
    const auto s9Only = ParseSeasonsJson(R"({
        "s6": false,
        "s9": true,
        "connect": { "s6": null, "s9": 44506, "arena": null }
    })");
    REQUIRE(s9Only.ok);
    CHECK(s9Only.s6.state == RealmState::Disabled);
    CHECK_FALSE(CanDialRealm(s9Only, RealmKey::SeasonSix));
    CHECK(CanDialRealm(s9Only, RealmKey::SeasonNine));
    CHECK(s9Only.s9.port == 44506);
    CHECK(RealmTabsToShow(s9Only) == std::vector<RealmKey>{RealmKey::SeasonNine});
    CHECK(PreferredDesktopRealm(s9Only) == RealmKey::SeasonNine);

    const auto bothDisabled = ParseSeasonsJson(R"({
        "s6": false,
        "s9": false,
        "connect": { "s6": null, "s9": null, "arena": null }
    })");
    REQUIRE(bothDisabled.ok);
    CHECK(RealmTabsToShow(bothDisabled).empty());
    CHECK_FALSE(PreferredDesktopRealm(bothDisabled).has_value());
}

TEST_CASE("Disabled S9 tab is hidden both when S6 is active and when S6 is disabled [data][season]")
{
    const auto s6Only = ParseSeasonsJson(R"({
        "s6": true,
        "s9": false,
        "connect": { "s6": 44406, "s9": null, "arena": null }
    })");
    REQUIRE(s6Only.ok);
    CHECK(s6Only.s6.state == RealmState::Active);
    CHECK(s6Only.s9.state == RealmState::Disabled);
    CHECK(RealmTabsToShow(s6Only) == std::vector<RealmKey>{RealmKey::SeasonSix});
    CHECK(PreferredDesktopRealm(s6Only) == RealmKey::SeasonSix);

    const auto s6AndClassic = ParseSeasonsJson(R"({
        "s6": true,
        "s9": false,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "classic": 44706, "arena": null }
    })");
    REQUIRE(s6AndClassic.ok);
    CHECK(s6AndClassic.s9.state == RealmState::Disabled);
    CHECK(RealmTabsToShow(s6AndClassic) == std::vector<RealmKey>{RealmKey::SeasonSix, RealmKey::Classic});

    const auto bothDisabled = ParseSeasonsJson(R"({
        "s6": false,
        "s9": false,
        "connect": { "s6": null, "s9": null, "arena": null }
    })");
    REQUIRE(bothDisabled.ok);
    CHECK(RealmTabsToShow(bothDisabled).empty());

    const auto bothActive = ParseSeasonsJson(kValidSeasons);
    REQUIRE(bothActive.ok);
    CHECK(RealmTabsToShow(bothActive) == std::vector<RealmKey>{RealmKey::SeasonSix, RealmKey::SeasonNine});

    auto s9Unknown = bothActive;
    s9Unknown.s9.state = RealmState::Unknown;
    CHECK(RealmTabsToShow(s9Unknown) == std::vector<RealmKey>{RealmKey::SeasonSix, RealmKey::SeasonNine});
}

TEST_CASE("ParseSeasonsJson parses optional active Classic 0.97d realm and includes Classic tab [data][season]")
{
    const auto res = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "classic": 44706, "arena": null }
    })");
    REQUIRE(res.ok);
    CHECK(res.classic.state == RealmState::Active);
    CHECK(res.classic.port == 44706);
    CHECK(IsRealmSupportedOnDesktop(RealmKey::Classic));
    CHECK(CanDialRealm(res, RealmKey::Classic));
    CHECK(RealmTabsToShow(res) == std::vector<RealmKey>{RealmKey::SeasonSix, RealmKey::SeasonNine, RealmKey::Classic});
    CHECK(FindRealmOfConnectPort(res, 44706) == RealmKey::Classic);

    const auto disabledClassic = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "classic": false,
        "connect": { "s6": 44406, "s9": 44506, "classic": 44706, "arena": null }
    })");
    REQUIRE(disabledClassic.ok);
    CHECK(disabledClassic.classic.state == RealmState::Disabled);
    CHECK_FALSE(CanDialRealm(disabledClassic, RealmKey::Classic));
    CHECK(RealmTabsToShow(disabledClassic) == std::vector<RealmKey>{RealmKey::SeasonSix, RealmKey::SeasonNine});
    CHECK_FALSE(FindRealmOfConnectPort(disabledClassic, 44706).has_value());

    const auto dupClassic = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "classic": 44406, "arena": null }
    })");
    CHECK_FALSE(dupClassic.ok);
    CHECK(dupClassic.errorKind == RealmFailureKind::DuplicatePort);
}

TEST_CASE("RefreshRealmMetadataWithFetcher fetches /website/data/classic and validates Classic worlds [data][season]")
{
    const char* classicSeasons = R"({
        "s6": true,
        "s9": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "classic": 44706, "arena": null }
    })";
    const char* classicWebsite = R"({
        "updatedAt": "2026-12-16T00:00:00Z",
        "worlds": [{
            "worldId": "classic-1",
            "season": "classic",
            "seasonBadge": "0.97d",
            "nameEn": "Classic Lorencia",
            "nameVi": "Lorencia Co Dien",
            "isRunning": true,
            "isOpen": true,
            "experienceMultiplier": 1.0,
            "totalPlayers": 4,
            "totalCapacity": 100,
            "servers": [{ "id": 0, "isRunning": true }]
        }],
        "servers": [{
            "id": 0,
            "players": 4,
            "capacity": 100,
            "isRunning": true,
            "experienceRate": 1,
            "masterExperienceRate": 0,
            "maximumLevel": 350,
            "maximumMasterLevel": 0,
            "maximumPartySize": 5,
            "maximumCharactersPerAccount": 5
        }]
    })";

    auto fetcher = [&](const std::string& url, long) -> HttpFetchResult {
        if (url.find("/data/seasons.json") != std::string::npos)
            return {true, 200, RealmFailureKind::None, classicSeasons};
        if (url.find("/website/data/classic") != std::string::npos)
            return {true, 200, RealmFailureKind::None, classicWebsite};
        return {false, 404, RealmFailureKind::Http, ""};
    };

    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::Classic, 44706);
    CHECK(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::Classic, fetcher));
    CHECK(cache.CanDialConnectEndpoint(RealmKey::Classic));
    CHECK(cache.CanDialGameServer(0));

    // Classic must reject S6 worlds returned under /website/data/classic
    auto wrongSeasonFetcher = [&](const std::string& url, long) -> HttpFetchResult {
        if (url.find("/data/seasons.json") != std::string::npos)
            return {true, 200, RealmFailureKind::None, classicSeasons};
        return {true, 200, RealmFailureKind::None, kValidWebsiteS6};
    };
    RealmFailureKind errKind = RealmFailureKind::None;
    std::string errPath;
    CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::Classic, wrongSeasonFetcher, 0, &errKind, &errPath));
    CHECK(errKind == RealmFailureKind::WrongTarget);
    CHECK(errPath == "worlds.season");
    cache.ClearAll();
}

TEST_CASE("SeasonNineClientState applies pure Classic 0.97d defaults and F5 59 feature overrides [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    auto& cs = SeasonNineClientState::Instance();
    cache.ClearAll();
    cs.Reset();

    CHECK_FALSE(cs.IsClassicRealm());
    CHECK_FALSE(cs.IsSeasonNineRealm());
    CHECK(cs.CashShopEnabled());
    CHECK(cs.MuHelperEnabled());
    CHECK(cs.MasterLevelEnabled());
    CHECK(cs.SdShieldEnabled());
    CHECK(cs.GensEnabled());
    CHECK(cs.SocketsEnabled());

    // Pre-F5 59 defaults when Classic realm is active
    cache.SwitchRealm(RealmKey::Classic, 44706);
    CHECK(cs.IsClassicRealm());
    CHECK_FALSE(cs.IsSeasonNineRealm());
    CHECK_FALSE(cs.CashShopEnabled());
    CHECK_FALSE(cs.MuHelperEnabled());
    CHECK_FALSE(cs.MasterLevelEnabled());
    CHECK_FALSE(cs.SdShieldEnabled());
    CHECK_FALSE(cs.GensEnabled());
    CHECK_FALSE(cs.SocketsEnabled());

    // F5 59 with optional MU Helper enabled on Classic still keeps post-0.97d systems off
    const std::string payload = R"({"v":2,"season":"classic","isClassic":true,"minimap":false,"cashShop":false,"muHelper":true,"masterLevel":false,"sdShield":false,"gens":false,"sockets":false})";
    const std::size_t pktSize = 5 + payload.size();
    std::vector<BYTE> pkt{0xC2, static_cast<BYTE>(pktSize >> 8), static_cast<BYTE>(pktSize & 0xFF), 0xF5, 0x59};
    pkt.insert(pkt.end(), payload.begin(), payload.end());
    CHECK(cs.HandlePacket(pkt.data(), static_cast<int32_t>(pkt.size())));
    CHECK(cs.IsClassicRealm());
    CHECK_FALSE(cs.IsSeasonNineRealm());
    CHECK_FALSE(cs.MinimapMarkersEnabled());
    CHECK_FALSE(cs.CashShopEnabled());
    CHECK(cs.MuHelperEnabled());
    CHECK_FALSE(cs.MasterLevelEnabled());
    CHECK_FALSE(cs.SdShieldEnabled());
    CHECK_FALSE(cs.GensEnabled());
    CHECK_FALSE(cs.SocketsEnabled());

    cache.ClearAll();
    cs.Reset();
}

TEST_CASE("Classic-only discovery hides disabled S6 and S9 tabs and prefers Classic 44706 [data][season]")
{
    const auto classicOnly = ParseSeasonsJson(R"({
        "s6": false,
        "s9": false,
        "classic": true,
        "connect": { "s6": null, "s9": null, "arena": null, "classic": 44706 }
    })");
    REQUIRE(classicOnly.ok);
    CHECK(classicOnly.s6.state == RealmState::Disabled);
    CHECK(classicOnly.s9.state == RealmState::Disabled);
    CHECK(classicOnly.classic.state == RealmState::Active);
    CHECK(RealmTabsToShow(classicOnly) == std::vector<RealmKey>{RealmKey::Classic});
    CHECK(PreferredDesktopRealm(classicOnly) == RealmKey::Classic);

    const auto arenaOnly = ParseSeasonsJson(R"({
        "s6": false,
        "s9": false,
        "arena": true,
        "classic": false,
        "connect": { "s6": null, "s9": null, "arena": 44606, "classic": null }
    })");
    REQUIRE(arenaOnly.ok);
    CHECK(RealmTabsToShow(arenaOnly) == std::vector<RealmKey>{RealmKey::Arena});
    CHECK(PreferredDesktopRealm(arenaOnly) == RealmKey::Arena);
}

TEST_CASE("payments stay off until the host's settings say otherwise, in all four realms [data][season][ingameshop]")
{
    auto& cache = RealmSessionCache::Instance();
    auto& cs = SeasonNineClientState::Instance();
    const auto receive = [&cs](const std::string& settings)
    {
        const std::size_t size = 5 + settings.size();
        std::vector<BYTE> packet{0xC2, static_cast<BYTE>(size >> 8), static_cast<BYTE>(size & 0xFF), 0xF5, 0x59};
        packet.insert(packet.end(), settings.begin(), settings.end());
        return cs.HandlePacket(packet.data(), static_cast<int32_t>(packet.size()));
    };

    for (const RealmKey realm : {RealmKey::SeasonSix, RealmKey::SeasonNine, RealmKey::Arena, RealmKey::Classic})
    {
        const std::string season(SeasonKeyForRealm(realm));
        CAPTURE(season);
        cache.ClearAll();
        cs.Reset();
        cache.SwitchRealm(realm, 44406);
        CHECK_FALSE(cs.PaymentsEnabled());

        const std::string start = R"({"v":2,"season":")" + season + R"(","isClassic":)" +
                                  (realm == RealmKey::Classic ? "true" : "false") + R"(,"cashShop":)";
        REQUIRE(receive(start + R"(true,"payments":true})"));
        CHECK(cs.PaymentsEnabled());
        CHECK(cs.CashShopEnabled());

        // The host turned both off meanwhile; an older server says nothing about payments.
        REQUIRE(receive(start + R"(false,"payments":false})"));
        CHECK_FALSE(cs.PaymentsEnabled());
        CHECK_FALSE(cs.CashShopEnabled());
        REQUIRE(receive(start + "true}"));
        CHECK_FALSE(cs.PaymentsEnabled());

        REQUIRE(receive(start + R"(true,"payments":true})"));
        cs.Reset();
        CHECK_FALSE(cs.PaymentsEnabled());
    }

    cache.ClearAll();
    cs.Reset();
}

TEST_CASE("CanToggleVipHotkey blocks Alt+U VIP hotkey in Classic realm and allows it on S6/S9 [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    auto& cs = SeasonNineClientState::Instance();
    cache.ClearAll();
    cs.Reset();

    CHECK(CanToggleVipHotkey(cs));

    cache.SwitchRealm(RealmKey::Classic, 44706);
    CHECK(cs.IsClassicRealm());
    CHECK_FALSE(CanToggleVipHotkey(cs));

    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK_FALSE(cs.IsClassicRealm());
    CHECK(CanToggleVipHotkey(cs));

    cache.ClearAll();
    cs.Reset();
}

TEST_CASE("Host-set world names and realm metadata cover all 4 realms in EN and VI [data][season]")
{
    const auto withClassic = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "arena": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606, "classic": 44706 }
    })");
    REQUIRE(withClassic.ok);
    CHECK(IsRealmSupportedOnDesktop(RealmKey::Classic));
    CHECK(withClassic.classic.state == RealmState::Active);
    CHECK(withClassic.classic.port == 44706);
    CHECK(FindRealmOfConnectPort(withClassic, 44706) == RealmKey::Classic);
    CHECK(RealmTabsToShow(withClassic) ==
          std::vector<RealmKey>{RealmKey::SeasonSix, RealmKey::SeasonNine, RealmKey::Arena, RealmKey::Classic});

    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    auto classicFetcher = [](const std::string& url, long) -> HttpFetchResult {
        if (url.find("/data/seasons.json") != std::string::npos)
        {
            return {true, 200, RealmFailureKind::None,
                    R"json({"s6":true,"s9":true,"classic":true,"connect":{"s6":44406,"s9":44506,"arena":null,"classic":44706}})json"};
        }
        if (url.find("/website/data/classic") != std::string::npos)
        {
            return {true, 200, RealmFailureKind::None,
                    R"json({"updatedAt":"2026-12-20T00:00:00Z","worlds":[{"worldId":"classic-1","season":"classic","seasonBadge":"Classic 0.97d","nameEn":"Classic 0.97d","nameVi":"Thế giới 1 — Khởi Nguyên (Classic 0.97d)","isRunning":true,"isOpen":true,"servers":[{"id":0,"isRunning":true}]}],"servers":[{"id":0,"isRunning":true}]})json"};
        }
        return {false, 404, RealmFailureKind::Http, ""};
    };
    cache.SwitchRealm(RealmKey::Classic, 44706);
    CHECK(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::Classic, classicFetcher));
    const auto classicSnap = cache.GetWebsiteData(RealmKey::Classic);
    REQUIRE(classicSnap.has_value());
    CHECK(BuildHostWorldGroupNames(*classicSnap, "en", "classic")[0] == "Classic 0.97d");
    CHECK(BuildHostWorldGroupNames(*classicSnap, "vi", "classic")[0] == "Thế giới 1 — Khởi Nguyên (Classic 0.97d)");

    struct RealmCase
    {
        const char* season;
        const char* nameEn;
        const char* nameVi;
    };
    const RealmCase cases[] = {
        {"s6", "Origin", "Khởi Nguyên (S6.3)"},
        {"s9", "Aurora", "Phượng Hoàng (S9)"},
        {"arena", "Champions Arena", "Đấu trường Quán quân"},
        {"classic", "Classic 0.97d", "Thế giới 1 — Khởi Nguyên (Classic 0.97d)"},
    };
    for (const RealmCase& c : cases)
    {
        const std::string body = std::string(R"json({"updatedAt":"2026-12-20T00:00:00Z","worlds":[{"worldId":"w0","season":")json")
            + c.season + R"json(","nameEn":")json" + c.nameEn + R"json(","nameVi":")json" + c.nameVi
            + R"json(","servers":[{"id":0,"isRunning":true}]}],"servers":[{"id":0,"isRunning":true}]})json";
        const WebsiteDataSnapshot snap = ParseWebsiteDataJson(body);
        CAPTURE(std::string(c.season));
        REQUIRE(snap.ok);
        CHECK(FindWorldSeasonForServerId(snap, 0) == std::optional<std::string>(c.season));
        CHECK(BuildHostWorldGroupNames(snap, "en", c.season)[0] == c.nameEn);
        CHECK(BuildHostWorldGroupNames(snap, "vi", c.season)[0] == c.nameVi);
    }

    const WebsiteDataSnapshot unsetSnap = ParseWebsiteDataJson(
        R"json({"updatedAt":"2026-12-20T00:00:00Z","worlds":[{"worldId":"w0","season":"s6","nameEn":"","nameVi":"","servers":[{"id":0,"isRunning":true}]}],"servers":[{"id":0,"isRunning":true}]})json");
    REQUIRE(unsetSnap.ok);
    const auto unsetNames = BuildHostWorldGroupNames(unsetSnap, "vi", "s6");
    REQUIRE(unsetNames.contains(0));
    CHECK(unsetNames.at(0).empty());
}

TEST_CASE("ParseSeasonsJson parses optional chat ports and stays compatible when absent or invalid [data][season]")
{
    const auto withDefaults = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "arena": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606, "classic": 44706 },
        "chat": { "s6": 45980, "s9": 46080, "arena": 46180, "classic": 46280 }
    })");
    REQUIRE(withDefaults.ok);
    CHECK(withDefaults.s6.chatPort == 45980);
    CHECK(withDefaults.s9.chatPort == 46080);
    CHECK(withDefaults.arena.chatPort == 46180);
    CHECK(withDefaults.classic.chatPort == 46280);

    const auto withCustom = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": null, "classic": 44706 },
        "chat": { "s6": 47555, "s9": 47666, "arena": null, "classic": 47777 }
    })");
    REQUIRE(withCustom.ok);
    CHECK(withCustom.s6.chatPort == 47555);
    CHECK(withCustom.s9.chatPort == 47666);
    CHECK(withCustom.arena.chatPort == 0);
    CHECK(withCustom.classic.chatPort == 47777);

    const auto withoutChat = ParseSeasonsJson(kValidSeasons);
    REQUIRE(withoutChat.ok);
    CHECK(withoutChat.s6.chatPort == 0);
    CHECK(withoutChat.s9.chatPort == 0);
    CHECK(withoutChat.arena.chatPort == 0);
    CHECK(withoutChat.classic.chatPort == 0);

    const auto nonObjectChat = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": null },
        "chat": null
    })");
    REQUIRE(nonObjectChat.ok);
    CHECK(nonObjectChat.s6.chatPort == 0);
    CHECK(nonObjectChat.s9.chatPort == 0);

    const auto invalidChatPorts = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": null, "classic": 44706 },
        "chat": { "s6": 0, "s9": 65536, "arena": true, "classic": "46280" }
    })");
    REQUIRE(invalidChatPorts.ok);
    CHECK(invalidChatPorts.s6.chatPort == 0);
    CHECK(invalidChatPorts.s9.chatPort == 0);
    CHECK(invalidChatPorts.arena.chatPort == 0);
    CHECK(invalidChatPorts.classic.chatPort == 0);
}

TEST_CASE("DefaultChatPortForRealm and ActiveChatPort resolve custom or per-realm default ports [data][season]")
{
    CHECK(DefaultChatPortForRealm("s6") == 45980);
    CHECK(DefaultChatPortForRealm("s9") == 46080);
    CHECK(DefaultChatPortForRealm("arena") == 46180);
    CHECK(DefaultChatPortForRealm("classic") == 46280);
    CHECK(DefaultChatPortForRealm("") == 45980);
    CHECK(DefaultChatPortForRealm("unknown") == 45980);

    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();

    // Without discovery, ActiveChatPort falls back per active realm.
    CHECK(cache.ActiveChatPort() == 45980);
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK(cache.ActiveChatPort() == 46080);
    cache.SwitchRealm(RealmKey::Arena, 44606);
    CHECK(cache.ActiveChatPort() == 46180);
    cache.SwitchRealm(RealmKey::Classic, 44706);
    CHECK(cache.ActiveChatPort() == 46280);

    // With custom chatPort in discovery, ActiveChatPort prefers discovered port and falls back only where 0.
    const auto custom = ParseSeasonsJson(R"({
        "s6": true,
        "s9": true,
        "arena": true,
        "classic": true,
        "connect": { "s6": 44406, "s9": 44506, "arena": 44606, "classic": 44706 },
        "chat": { "s6": 47555, "s9": 0, "classic": 47777 }
    })");
    REQUIRE(custom.ok);
    cache.SetDiscovery(custom);

    cache.SwitchRealm(RealmKey::SeasonSix, 44406);
    CHECK(cache.ActiveChatPort() == 47555);
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK(cache.ActiveChatPort() == 46080);
    cache.SwitchRealm(RealmKey::Arena, 44606);
    CHECK(cache.ActiveChatPort() == 46180);
    cache.SwitchRealm(RealmKey::Classic, 44706);
    CHECK(cache.ActiveChatPort() == 47777);

    cache.ClearAll();
}

TEST_CASE("RealmDiscovery: a server's VIP and PvP settings are read, and an older server that names none has PvP and no VIP")
{
    std::string text = kValidWebsiteS6;
    const WebsiteDataSnapshot older = ParseWebsiteDataJson(text);
    REQUIRE(older.ok);
    REQUIRE_FALSE(older.servers.empty());
    CHECK_FALSE(older.servers[0].vipOnly);
    CHECK(older.servers[0].pvpEnabled);

    const std::string last = "\"maximumCharactersPerAccount\": 5";
    REQUIRE(text.find(last) != std::string::npos);
    text.replace(text.find(last), last.size(), last + ", \"vipOnly\": true, \"pvpEnabled\": false");
    const WebsiteDataSnapshot now = ParseWebsiteDataJson(text);
    REQUIRE(now.ok);
    CHECK(now.servers[0].vipOnly);
    CHECK_FALSE(now.servers[0].pvpEnabled);
}

TEST_CASE("F5 59 game connection sets active realm authoritatively across all 4 seasons [data][season]")
{
    auto& cache = RealmSessionCache::Instance();
    auto& cs = SeasonNineClientState::Instance();
    const auto sendF559 = [&cs](const std::string& payload)
    {
        const std::size_t size = 5 + payload.size();
        std::vector<BYTE> pkt{0xC2, static_cast<BYTE>(size >> 8), static_cast<BYTE>(size & 0xFF), 0xF5, 0x59};
        pkt.insert(pkt.end(), payload.begin(), payload.end());
        return cs.HandlePacket(pkt.data(), static_cast<int32_t>(pkt.size()));
    };

    cache.ClearAll();
    cs.Reset();
    CHECK_FALSE(cache.IsRealmFromGameConnection());
    CHECK(cache.ActiveRealm() == RealmKey::SeasonSix);

    // Website metadata unreachable; game connection announces Season 9 with minimal pre-character payload.
    REQUIRE(sendF559(R"({"v":2,"season":"s9","realm":"s9","isClassic":false,"isArena":false})"));
    CHECK(cache.IsRealmFromGameConnection());
    CHECK(cache.ActiveRealm() == RealmKey::SeasonNine);
    CHECK(cs.IsSeasonNineRealm());
    CHECK_FALSE(cs.IsClassicRealm());
    // Minimal identity-only payload must not clobber default feature flags.
    CHECK(cs.CashShopEnabled());
    CHECK(cs.MasterLevelEnabled());

    // Transition S9 -> S6 -> Classic -> Arena in one session.
    REQUIRE(sendF559(R"({"v":2,"season":"s6","realm":"s6","isClassic":false,"isArena":false})"));
    CHECK(cache.ActiveRealm() == RealmKey::SeasonSix);
    CHECK_FALSE(cs.IsSeasonNineRealm());
    CHECK_FALSE(cs.IsClassicRealm());

    REQUIRE(sendF559(R"({"v":2,"season":"classic","realm":"classic","isClassic":true,"isArena":false})"));
    CHECK(cache.ActiveRealm() == RealmKey::Classic);
    CHECK_FALSE(cs.IsSeasonNineRealm());
    CHECK(cs.IsClassicRealm());

    // Arena keeps "season":"s6" for older clients while sending "realm":"arena","isArena":true.
    REQUIRE(sendF559(R"({"v":2,"season":"s6","realm":"arena","isClassic":false,"isArena":true})"));
    CHECK(cache.ActiveRealm() == RealmKey::Arena);
    CHECK_FALSE(cs.IsSeasonNineRealm());
    CHECK_FALSE(cs.IsClassicRealm());

    // SwitchRealm and ClearAll reset game-connection precedence.
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    CHECK_FALSE(cache.IsRealmFromGameConnection());
    cache.ClearAll();
    cs.Reset();
    CHECK_FALSE(cache.IsRealmFromGameConnection());
}

TEST_CASE("Direct login stays open when website is unreachable, still blocks bad/wrong/closed answers [data][season]")
{
    auto& cache = RealmSessionCache::Instance();

    // 1. Timeout, Network, Tls, BadConfig on initial direct mode leave ConnectServer, GameServer, and reconnect open.
    for (const RealmFailureKind kind : {RealmFailureKind::Timeout, RealmFailureKind::Network, RealmFailureKind::Tls})
    {
        CAPTURE(static_cast<int>(kind));
        cache.ClearAll();
        auto unreachable = [kind](const std::string&, long) -> HttpFetchResult {
            return {false, 0, kind, ""};
        };
        RealmFailureKind outKind = RealmFailureKind::None;
        CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonSix, unreachable, 0, &outKind));
        CHECK(outKind == kind);
        CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonSix));
        CHECK(cache.CanDialGameServer(0));
        CHECK(cache.BeginServerConnectRequest(0));
        int chosen = -1;
        CHECK(cache.ConsumeValidPendingServerChoice(&chosen));
        CHECK(chosen == 0);
    }

    // BadConfig (refused endpoint) also leaves direct login open before any discovery succeeds.
    {
        cache.ClearAll();
        MetadataEndpoint bad{};
        bad.ok = false;
        RealmFailureKind outKind = RealmFailureKind::None;
        auto unused = [](const std::string&, long) -> HttpFetchResult { return {false, 0, RealmFailureKind::Network, ""}; };
        CHECK_FALSE(RefreshRealmMetadataWithFetcher(bad, RealmKey::SeasonSix, unused, 0, &outKind));
        CHECK(outKind == RealmFailureKind::BadConfig);
        CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonSix));
        CHECK(cache.CanDialGameServer(0));
    }

    // 1b. Tunnel/proxy HTTP 502/503/504/52x mean the host's website is down: leave direct login & reconnect open.
    for (const int status : {502, 503, 504, 520, 522, 526})
    {
        CAPTURE(status);
        cache.ClearAll();
        auto proxyDown = [status](const std::string&, long) -> HttpFetchResult {
            return {false, status, RealmFailureKind::Http, ""};
        };
        CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonSix, proxyDown));
        CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonSix));
        CHECK(cache.CanDialGameServer(0));
    }

    // 1c. HTTP 404 stays blocked as before.
    {
        cache.ClearAll();
        auto notFound = [](const std::string&, long) -> HttpFetchResult {
            return {false, 404, RealmFailureKind::Http, ""};
        };
        CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonSix, notFound));
        CHECK_FALSE(cache.CanDialConnectEndpoint(RealmKey::SeasonSix));
        CHECK_FALSE(cache.CanDialGameServer(0));
    }

    // 2. When the website DOES answer with closed season, bad schema, or wrong realm, dialing stays blocked.
    {
        cache.ClearAll();
        auto closedS6 = [](const std::string&, long) -> HttpFetchResult {
            return {true, 200, RealmFailureKind::None, R"({"s6":false,"s9":true,"connect":{"s6":null,"s9":44506,"arena":null}})"};
        };
        CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonSix, closedS6));
        CHECK_FALSE(cache.CanDialConnectEndpoint(RealmKey::SeasonSix));
        CHECK_FALSE(cache.CanDialGameServer(0));
        CHECK_FALSE(cache.BeginServerConnectRequest(0));
    }
    {
        cache.ClearAll();
        auto badSchema = [](const std::string&, long) -> HttpFetchResult {
            return {true, 200, RealmFailureKind::None, R"({"invalid":true})"};
        };
        CHECK_FALSE(RefreshRealmMetadataWithFetcher(LoopbackDevEndpoint(), RealmKey::SeasonSix, badSchema));
        CHECK_FALSE(cache.CanDialConnectEndpoint(RealmKey::SeasonSix));
    }

    // 3. F5 59 announcing s9/classic/arena without discovery keeps direct connect & reconnect open for that realm.
    for (const RealmKey realm : {RealmKey::SeasonNine, RealmKey::Classic, RealmKey::Arena})
    {
        cache.ClearAll();
        cache.ApplyRealmFromGameConnection(realm);
        CHECK(cache.CanDialConnectEndpoint(realm));
        CHECK(cache.CanDialGameServer(0));
        CHECK(cache.BeginServerConnectRequest(0));
        CHECK(cache.ConsumeValidPendingServerChoice());
    }

    cache.ClearAll();
}
