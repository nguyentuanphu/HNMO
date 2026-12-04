#include "stdafx.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include "GameLogic/SeasonNine/SeasonNineClientState.h"

#include "json.hpp"
#include <curl/curl.h>

#include <limits>
#include <memory>
#include <set>

namespace GameLogic::SeasonNine
{
namespace
{
using nlohmann::json;

struct CurlDeleter
{
    void operator()(CURL* handle) const noexcept
    {
        if (handle != nullptr)
        {
            curl_easy_cleanup(handle);
        }
    }
};

using CurlHandle = std::unique_ptr<CURL, CurlDeleter>;

std::optional<uint16_t> ParseValidPort(const json& value, RealmFailureKind& errKind)
{
    errKind = RealmFailureKind::None;
    if (value.is_null() || (value.is_boolean() && !value.get<bool>()))
    {
        return std::nullopt;
    }
    if (value.is_boolean() || value.is_number_float() || !value.is_number_integer())
    {
        errKind = RealmFailureKind::BadPort;
        return std::nullopt;
    }
    if (value.is_number_unsigned())
    {
        const uint64_t raw = value.get<uint64_t>();
        if (raw < 1 || raw > 65535)
        {
            errKind = RealmFailureKind::BadPort;
            return std::nullopt;
        }
        return static_cast<uint16_t>(raw);
    }
    const int64_t raw = value.get<int64_t>();
    if (raw < 1 || raw > 65535)
    {
        errKind = RealmFailureKind::BadPort;
        return std::nullopt;
    }
    return static_cast<uint16_t>(raw);
}

bool ReadNonNegativeInt(const json& obj, const char* key, int defaultValue, int& outValue, std::string_view prefix,
                        std::string& errorPath)
{
    const auto it = obj.find(key);
    if (it == obj.end())
    {
        outValue = defaultValue;
        return true;
    }
    if (it->is_boolean() || it->is_number_float() || !it->is_number_integer())
    {
        errorPath = std::string(prefix) + "." + key;
        return false;
    }
    if (it->is_number_unsigned())
    {
        const uint64_t raw = it->get<uint64_t>();
        if (raw > static_cast<uint64_t>(std::numeric_limits<int>::max()))
        {
            errorPath = std::string(prefix) + "." + key;
            return false;
        }
        outValue = static_cast<int>(raw);
        return true;
    }
    const int64_t raw = it->get<int64_t>();
    if (raw < 0 || raw > static_cast<int64_t>(std::numeric_limits<int>::max()))
    {
        errorPath = std::string(prefix) + "." + key;
        return false;
    }
    outValue = static_cast<int>(raw);
    return true;
}

bool ReadNonNegativeDouble(const json& obj, const char* key, double defaultValue, double& outValue,
                           std::string_view prefix, std::string& errorPath)
{
    const auto it = obj.find(key);
    if (it == obj.end())
    {
        outValue = defaultValue;
        return true;
    }
    if (it->is_boolean() || !it->is_number())
    {
        errorPath = std::string(prefix) + "." + key;
        return false;
    }
    const double raw = it->get<double>();
    if (raw < 0.0)
    {
        errorPath = std::string(prefix) + "." + key;
        return false;
    }
    outValue = raw;
    return true;
}

bool ReadOptionalBool(const json& obj, const char* key, bool defaultValue, bool& outValue, std::string_view prefix,
                      std::string& errorPath)
{
    const auto it = obj.find(key);
    if (it == obj.end())
    {
        outValue = defaultValue;
        return true;
    }
    if (!it->is_boolean())
    {
        errorPath = std::string(prefix) + "." + key;
        return false;
    }
    outValue = it->get<bool>();
    return true;
}

bool ReadOptionalString(const json& obj, const char* key, std::string& outValue, std::string_view prefix,
                        std::string& errorPath)
{
    const auto it = obj.find(key);
    if (it == obj.end())
    {
        outValue.clear();
        return true;
    }
    if (!it->is_string())
    {
        errorPath = std::string(prefix) + "." + key;
        return false;
    }
    outValue = it->get<std::string>();
    return true;
}

bool ReadRequiredServerId(const json& obj, int& outId, std::string_view path, std::string& errorPath)
{
    const auto it = obj.find("id");
    if (it == obj.end() || it->is_boolean() || it->is_number_float() || !it->is_number_integer())
    {
        errorPath = std::string(path) + ".id";
        return false;
    }
    if (it->is_number_unsigned())
    {
        const uint64_t raw = it->get<uint64_t>();
        if (raw > 65535u)
        {
            errorPath = std::string(path) + ".id";
            return false;
        }
        outId = static_cast<int>(raw);
        return true;
    }
    const int64_t raw = it->get<int64_t>();
    if (raw < 0 || raw > 65535)
    {
        errorPath = std::string(path) + ".id";
        return false;
    }
    outId = static_cast<int>(raw);
    return true;
}

size_t CurlWriteToString(void* ptr, size_t size, size_t nmemb, void* userdata) noexcept
{
    try
    {
        if (ptr == nullptr || userdata == nullptr || size == 0 || nmemb == 0)
        {
            return 0;
        }
        const size_t bytes = size * nmemb;
        auto* out = static_cast<std::string*>(userdata);
        out->append(static_cast<const char*>(ptr), bytes);
        return bytes;
    }
    catch (...)
    {
        return 0;
    }
}

void EnsureCurlGlobalInit()
{
    static std::once_flag flag;
    std::call_once(flag, [] { curl_global_init(CURL_GLOBAL_DEFAULT); });
}

void MarkAllUnknown(SeasonsDiscoveryResult& result, RealmFailureKind kind)
{
    result.errorKind = kind;
    result.s6 = {RealmState::Unknown, 0, kind, 0};
    result.s9 = {RealmState::Unknown, 0, kind, 0};
    result.arena = {RealmState::Unknown, 0, kind, 0};
}
} // namespace

const RealmObservation& SeasonsDiscoveryResult::For(RealmKey key) const
{
    switch (key)
    {
    case RealmKey::SeasonNine:
        return s9;
    case RealmKey::Arena:
        return arena;
    case RealmKey::SeasonSix:
    default:
        return s6;
    }
}

SeasonsDiscoveryResult ParseSeasonsJson(std::string_view jsonText, uint16_t effectiveS6Port)
{
    SeasonsDiscoveryResult result;
    try
    {
        const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
        if (parsed.is_discarded() || !parsed.is_object())
        {
            result.errorPath = "$";
            MarkAllUnknown(result, RealmFailureKind::BadJson);
            return result;
        }

        const auto s6It = parsed.find("s6");
        if (s6It == parsed.end() || !s6It->is_boolean())
        {
            result.errorPath = "s6";
            MarkAllUnknown(result, RealmFailureKind::BadSchema);
            return result;
        }
        const auto s9It = parsed.find("s9");
        if (s9It == parsed.end() || !s9It->is_boolean())
        {
            result.errorPath = "s9";
            MarkAllUnknown(result, RealmFailureKind::BadSchema);
            return result;
        }
        bool arenaEnabled = true;
        if (const auto arenaIt = parsed.find("arena"); arenaIt != parsed.end())
        {
            if (!arenaIt->is_boolean())
            {
                result.errorPath = "arena";
                MarkAllUnknown(result, RealmFailureKind::BadSchema);
                return result;
            }
            arenaEnabled = arenaIt->get<bool>();
        }

        const auto connectIt = parsed.find("connect");
        if (connectIt == parsed.end() || !connectIt->is_object())
        {
            result.errorPath = "connect";
            MarkAllUnknown(result, RealmFailureKind::BadSchema);
            return result;
        }

        const json& connect = *connectIt;
        const bool s6Enabled = s6It->get<bool>();
        const bool s9Enabled = s9It->get<bool>();

        auto parseRealm = [&](const char* key, bool flagEnabled, bool requiredKey) -> RealmObservation {
            const auto it = connect.find(key);
            if (it == connect.end())
            {
                if (requiredKey)
                {
                    if (result.errorPath.empty())
                    {
                        result.errorPath = std::string("connect.") + key;
                    }
                    return {RealmState::Unknown, 0, RealmFailureKind::BadSchema, 0};
                }
                return {RealmState::Disabled, 0, RealmFailureKind::None, 0};
            }

            RealmFailureKind portErr = RealmFailureKind::None;
            const auto port = ParseValidPort(*it, portErr);
            if (portErr != RealmFailureKind::None)
            {
                if (result.errorPath.empty())
                {
                    result.errorPath = std::string("connect.") + key;
                }
                return {RealmState::Unknown, 0, portErr, 0};
            }
            // Policy: if outer flag is false (e.g. s9:false because bridge S9 pack is absent),
            // even with a valid connect.s9 port the desktop treats the realm as Disabled (non-dialable).
            if (!flagEnabled || !port.has_value())
            {
                return {RealmState::Disabled, 0, RealmFailureKind::None, 0};
            }
            return {RealmState::Active, *port, RealmFailureKind::None, 0};
        };

        result.s6 = parseRealm("s6", s6Enabled, true);
        result.s9 = parseRealm("s9", s9Enabled, true);
        result.arena = parseRealm("arena", arenaEnabled, true);

        if (result.s6.reason == RealmFailureKind::BadSchema || result.s9.reason == RealmFailureKind::BadSchema
            || result.arena.reason == RealmFailureKind::BadSchema)
        {
            result.errorKind = RealmFailureKind::BadSchema;
            return result;
        }
        if (result.s6.reason == RealmFailureKind::BadPort || result.s9.reason == RealmFailureKind::BadPort
            || result.arena.reason == RealmFailureKind::BadPort)
        {
            result.errorKind = RealmFailureKind::BadPort;
            return result;
        }

        std::set<uint16_t> seenPorts;
        std::set<uint16_t> dupPorts;
        if (effectiveS6Port >= 1)
        {
            seenPorts.insert(effectiveS6Port);
        }
        auto checkDupe = [&](const RealmObservation& obs, bool checkAgainstEffectiveS6) {
            if (obs.state != RealmState::Active)
            {
                return;
            }
            if (!checkAgainstEffectiveS6 && effectiveS6Port >= 1 && obs.port == effectiveS6Port)
            {
                return; // same S6 port is expected for S6 itself
            }
            if (!seenPorts.insert(obs.port).second)
            {
                dupPorts.insert(obs.port);
            }
        };
        checkDupe(result.s6, false);
        checkDupe(result.s9, true);
        checkDupe(result.arena, true);

        if (!dupPorts.empty())
        {
            auto applyDupe = [&](RealmObservation& obs) {
                if (obs.state == RealmState::Active && dupPorts.count(obs.port) > 0)
                {
                    obs = {RealmState::Unknown, 0, RealmFailureKind::DuplicatePort, 0};
                }
            };
            applyDupe(result.s6);
            applyDupe(result.s9);
            applyDupe(result.arena);
            result.errorKind = RealmFailureKind::DuplicatePort;
            result.errorPath = "connect";
            return result;
        }

        result.ok = true;
        return result;
    }
    catch (const json::exception&)
    {
        result.errorPath = "$";
        MarkAllUnknown(result, RealmFailureKind::BadJson);
        return result;
    }
}

WebsiteDataSnapshot ParseWebsiteDataJson(std::string_view jsonText)
{
    WebsiteDataSnapshot snapshot;
    auto fail = [&](RealmFailureKind kind, std::string path) -> WebsiteDataSnapshot {
        WebsiteDataSnapshot err;
        err.ok = false;
        err.errorKind = kind;
        err.errorPath = std::move(path);
        return err;
    };

    try
    {
        const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
        if (parsed.is_discarded() || !parsed.is_object())
        {
            return fail(RealmFailureKind::BadJson, "$");
        }

        if (!ReadOptionalString(parsed, "updatedAt", snapshot.updatedAt, "$", snapshot.errorPath))
        {
            return fail(RealmFailureKind::BadSchema, snapshot.errorPath);
        }

        const auto worldsIt = parsed.find("worlds");
        if (worldsIt == parsed.end() || !worldsIt->is_array())
        {
            return fail(RealmFailureKind::BadSchema, "worlds");
        }
        const auto serversIt = parsed.find("servers");
        if (serversIt == parsed.end() || !serversIt->is_array())
        {
            return fail(RealmFailureKind::BadSchema, "servers");
        }

        std::set<std::string> seenWorldIds;
        std::map<int, std::string> worldIdByServerId;
        std::map<int, std::string> seasonByServerId;

        for (size_t wi = 0; wi < worldsIt->size(); ++wi)
        {
            const json& w = (*worldsIt)[wi];
            const std::string wPrefix = "worlds[" + std::to_string(wi) + "]";
            if (!w.is_object())
            {
                return fail(RealmFailureKind::BadSchema, wPrefix);
            }

            WebsiteWorldInfo info;
            if (!ReadOptionalString(w, "worldId", info.worldId, wPrefix, snapshot.errorPath) || info.worldId.empty())
            {
                return fail(RealmFailureKind::BadSchema, wPrefix + ".worldId");
            }
            if (!seenWorldIds.insert(info.worldId).second)
            {
                return fail(RealmFailureKind::BadSchema, wPrefix + ".worldId");
            }

            if (!ReadOptionalString(w, "season", info.season, wPrefix, snapshot.errorPath)
                || (info.season != "s6" && info.season != "s9"))
            {
                return fail(RealmFailureKind::BadSchema, wPrefix + ".season");
            }

            if (!ReadOptionalString(w, "seasonBadge", info.seasonBadge, wPrefix, snapshot.errorPath)
                || !ReadOptionalString(w, "nameEn", info.nameEn, wPrefix, snapshot.errorPath)
                || !ReadOptionalString(w, "nameVi", info.nameVi, wPrefix, snapshot.errorPath)
                || !ReadOptionalBool(w, "isRunning", false, info.isRunning, wPrefix, snapshot.errorPath)
                || !ReadOptionalBool(w, "isOpen", false, info.isOpen, wPrefix, snapshot.errorPath)
                || !ReadNonNegativeDouble(w, "experienceMultiplier", 1.0, info.experienceMultiplier, wPrefix,
                                          snapshot.errorPath)
                || !ReadNonNegativeInt(w, "totalPlayers", 0, info.totalPlayers, wPrefix, snapshot.errorPath)
                || !ReadNonNegativeInt(w, "totalCapacity", 0, info.totalCapacity, wPrefix, snapshot.errorPath))
            {
                return fail(RealmFailureKind::BadSchema, snapshot.errorPath);
            }

            const auto wsIt = w.find("servers");
            if (wsIt == w.end() || !wsIt->is_array())
            {
                return fail(RealmFailureKind::BadSchema, wPrefix + ".servers");
            }

            for (size_t si = 0; si < wsIt->size(); ++si)
            {
                const json& ws = (*wsIt)[si];
                const std::string wsPrefix = wPrefix + ".servers[" + std::to_string(si) + "]";
                if (!ws.is_object())
                {
                    return fail(RealmFailureKind::BadSchema, wsPrefix);
                }
                int srvId = -1;
                if (!ReadRequiredServerId(ws, srvId, wsPrefix, snapshot.errorPath))
                {
                    return fail(RealmFailureKind::BadSchema, snapshot.errorPath);
                }
                bool nestedRunning = false;
                if (!ReadOptionalBool(ws, "isRunning", true, nestedRunning, wsPrefix, snapshot.errorPath))
                {
                    return fail(RealmFailureKind::BadSchema, snapshot.errorPath);
                }
                if (!seasonByServerId.emplace(srvId, info.season).second)
                {
                    return fail(RealmFailureKind::BadSchema, wsPrefix + ".id");
                }
                worldIdByServerId.emplace(srvId, info.worldId);
                info.serverIds.push_back(srvId);
            }

            snapshot.worlds.push_back(std::move(info));
        }

        std::set<int> seenTopServerIds;
        for (size_t si = 0; si < serversIt->size(); ++si)
        {
            const json& s = (*serversIt)[si];
            const std::string sPrefix = "servers[" + std::to_string(si) + "]";
            if (!s.is_object())
            {
                return fail(RealmFailureKind::BadSchema, sPrefix);
            }

            WebsiteServerInfo srv;
            if (!ReadRequiredServerId(s, srv.id, sPrefix, snapshot.errorPath))
            {
                return fail(RealmFailureKind::BadSchema, snapshot.errorPath);
            }
            if (!seenTopServerIds.insert(srv.id).second)
            {
                return fail(RealmFailureKind::BadSchema, sPrefix + ".id");
            }

            const auto ownerWorldIt = worldIdByServerId.find(srv.id);
            const auto ownerSeasonIt = seasonByServerId.find(srv.id);
            if (ownerWorldIt == worldIdByServerId.end() || ownerSeasonIt == seasonByServerId.end())
            {
                return fail(RealmFailureKind::BadSchema, sPrefix + ".id");
            }

            std::string optWorldId;
            if (!ReadOptionalString(s, "worldId", optWorldId, sPrefix, snapshot.errorPath))
            {
                return fail(RealmFailureKind::BadSchema, snapshot.errorPath);
            }
            if (!optWorldId.empty() && optWorldId != ownerWorldIt->second)
            {
                return fail(RealmFailureKind::BadSchema, sPrefix + ".worldId");
            }

            std::string optSeason;
            if (!ReadOptionalString(s, "season", optSeason, sPrefix, snapshot.errorPath))
            {
                return fail(RealmFailureKind::BadSchema, snapshot.errorPath);
            }
            if (!optSeason.empty() && optSeason != ownerSeasonIt->second)
            {
                return fail(RealmFailureKind::BadSchema, sPrefix + ".season");
            }

            if (!ReadNonNegativeInt(s, "players", 0, srv.players, sPrefix, snapshot.errorPath)
                || !ReadNonNegativeInt(s, "capacity", 0, srv.capacity, sPrefix, snapshot.errorPath)
                || !ReadOptionalBool(s, "isRunning", true, srv.isRunning, sPrefix, snapshot.errorPath)
                || !ReadNonNegativeDouble(s, "experienceRate", 1.0, srv.experienceRate, sPrefix, snapshot.errorPath)
                || !ReadNonNegativeDouble(s, "masterExperienceRate", 1.0, srv.masterExperienceRate, sPrefix,
                                          snapshot.errorPath)
                || !ReadNonNegativeInt(s, "maximumLevel", 400, srv.maximumLevel, sPrefix, snapshot.errorPath)
                || !ReadNonNegativeInt(s, "maximumMasterLevel", 200, srv.maximumMasterLevel, sPrefix,
                                       snapshot.errorPath)
                || !ReadNonNegativeInt(s, "maximumPartySize", 5, srv.maximumPartySize, sPrefix, snapshot.errorPath)
                || !ReadNonNegativeInt(s, "maximumCharactersPerAccount", 5, srv.maximumCharactersPerAccount, sPrefix,
                                       snapshot.errorPath))
            {
                return fail(RealmFailureKind::BadSchema, snapshot.errorPath);
            }

            snapshot.servers.push_back(srv);
        }

        // Every server referenced inside worlds[*].servers must also exist in top-level servers[].
        for (const auto& [srvId, _] : seasonByServerId)
        {
            if (seenTopServerIds.count(srvId) == 0)
            {
                return fail(RealmFailureKind::BadSchema, "worlds.servers.id");
            }
        }

        snapshot.serverSeasonIndex = std::move(seasonByServerId);
        snapshot.ok = true;
        return snapshot;
    }
    catch (const json::exception&)
    {
        return fail(RealmFailureKind::BadJson, "$");
    }
}

std::string BuildWebBaseUrl(std::string_view host, int webPort)
{
    const std::string_view cleanHost = host.empty() ? std::string_view("localhost") : host;
    const int validPort = (webPort >= 1 && webPort <= 65535) ? webPort : 8080;
    return "http://" + std::string(cleanHost) + ":" + std::to_string(validPort);
}

bool CanDialRealm(const SeasonsDiscoveryResult& discovery, RealmKey realm)
{
    if (!discovery.ok)
    {
        return false;
    }
    const auto& obs = discovery.For(realm);
    return obs.state == RealmState::Active && obs.port >= 1;
}

bool IsRealmSupportedOnDesktop(RealmKey realm)
{
    return realm == RealmKey::SeasonSix || realm == RealmKey::SeasonNine;
}

std::vector<RealmKey> RealmTabsToShow(const SeasonsDiscoveryResult& discovery)
{
    std::vector<RealmKey> tabs;
    if (!discovery.ok)
    {
        return tabs;
    }
    for (const RealmKey realm : {RealmKey::SeasonSix, RealmKey::SeasonNine, RealmKey::Arena})
    {
        if (IsRealmSupportedOnDesktop(realm))
        {
            tabs.push_back(realm);
        }
    }
    return tabs;
}

std::optional<RealmKey> FindRealmOfConnectPort(const SeasonsDiscoveryResult& discovery, uint16_t connectPort)
{
    if (connectPort == 0)
    {
        return std::nullopt;
    }
    for (const RealmKey realm : {RealmKey::SeasonSix, RealmKey::SeasonNine, RealmKey::Arena})
    {
        if (IsRealmSupportedOnDesktop(realm) && CanDialRealm(discovery, realm) && discovery.For(realm).port == connectPort)
        {
            return realm;
        }
    }
    return std::nullopt;
}

std::optional<std::string> FindWorldSeasonForServerId(const WebsiteDataSnapshot& snapshot, int serverId)
{
    if (!snapshot.ok)
    {
        return std::nullopt;
    }
    const auto it = snapshot.serverSeasonIndex.find(serverId);
    if (it != snapshot.serverSeasonIndex.end())
    {
        return it->second;
    }
    return std::nullopt;
}

bool RefreshRealmMetadata(const std::string& host, int webPort, RealmKey targetRealm)
{
    return RefreshRealmMetadataWithFetcher(host, webPort, targetRealm, &FetchHttpJson, 0, nullptr, nullptr);
}

bool RefreshRealmMetadataWithFetcher(const std::string& host, int webPort, RealmKey targetRealm,
                                     const HttpGetFn& fetcher, uint16_t effectiveS6Port,
                                     RealmFailureKind* outErrorKind, std::string* outErrorPath)
{
    auto setErr = [&](RealmFailureKind kind, std::string_view path) {
        if (outErrorKind != nullptr)
        {
            *outErrorKind = kind;
        }
        if (outErrorPath != nullptr)
        {
            *outErrorPath = std::string(path);
        }
    };

    if (!IsRealmSupportedOnDesktop(targetRealm))
    {
        // Answered here, without a request: the desktop client has no Arena, so asking the web server would only fail
        // (or offer a realm it can't enter). The cache and the active realm stay as they are.
        setErr(RealmFailureKind::Unsupported, "targetRealm");
        return false;
    }

    auto& cache = RealmSessionCache::Instance();
    const uint64_t expectedGen = cache.Generation();
    const uint64_t order = cache.BeginRefresh(targetRealm);
    const std::string base = BuildWebBaseUrl(host, webPort);

    const HttpFetchResult seasonsResp = fetcher(base + "/data/seasons.json", 2500);
    if (!seasonsResp.ok)
    {
        cache.FailRefreshIfCurrent(order, expectedGen, targetRealm, nullptr);
        setErr(seasonsResp.failureKind != RealmFailureKind::None ? seasonsResp.failureKind : RealmFailureKind::Network,
               "/data/seasons.json");
        return false;
    }

    const SeasonsDiscoveryResult discovery = ParseSeasonsJson(seasonsResp.body, effectiveS6Port);
    if (!discovery.ok)
    {
        cache.FailRefreshIfCurrent(order, expectedGen, targetRealm, &discovery);
        setErr(discovery.errorKind, discovery.errorPath);
        return false;
    }
    if (!CanDialRealm(discovery, targetRealm))
    {
        cache.FailRefreshIfCurrent(order, expectedGen, targetRealm, &discovery);
        setErr(RealmFailureKind::WrongTarget, "connect");
        return false;
    }

    const std::string dataPath = (targetRealm == RealmKey::SeasonNine) ? "/website/data/s9" : "/website/data";
    const HttpFetchResult dataResp = fetcher(base + dataPath, 2500);
    if (!dataResp.ok)
    {
        cache.FailRefreshIfCurrent(order, expectedGen, targetRealm, nullptr);
        setErr(dataResp.failureKind != RealmFailureKind::None ? dataResp.failureKind : RealmFailureKind::Network,
               dataPath);
        return false;
    }

    const WebsiteDataSnapshot snapshot = ParseWebsiteDataJson(dataResp.body);
    if (!snapshot.ok)
    {
        cache.FailRefreshIfCurrent(order, expectedGen, targetRealm, nullptr);
        setErr(snapshot.errorKind != RealmFailureKind::None ? snapshot.errorKind : RealmFailureKind::BadSchema,
               snapshot.errorPath);
        return false;
    }

    const std::string expectedSeason = (targetRealm == RealmKey::SeasonNine) ? "s9" : "s6";
    for (const auto& w : snapshot.worlds)
    {
        if (w.season != expectedSeason)
        {
            cache.FailRefreshIfCurrent(order, expectedGen, targetRealm, nullptr);
            setErr(RealmFailureKind::WrongTarget, "worlds.season");
            return false;
        }
    }

    if (!cache.CommitRefreshIfCurrent(order, expectedGen, targetRealm, discovery, snapshot))
    {
        setErr(RealmFailureKind::WrongTarget, "generation");
        return false;
    }

    setErr(RealmFailureKind::None, "");
    return true;
}

HttpFetchResult FetchHttpJson(const std::string& url, long timeoutMs)
{
    HttpFetchResult res;
    EnsureCurlGlobalInit();
    CurlHandle curl(curl_easy_init());
    if (!curl)
    {
        res.failureKind = RealmFailureKind::Network;
        return res;
    }

    if (curl_easy_setopt(curl.get(), CURLOPT_URL, url.c_str()) != CURLE_OK
        || curl_easy_setopt(curl.get(), CURLOPT_WRITEFUNCTION, &CurlWriteToString) != CURLE_OK
        || curl_easy_setopt(curl.get(), CURLOPT_WRITEDATA, &res.body) != CURLE_OK
        || curl_easy_setopt(curl.get(), CURLOPT_NOSIGNAL, 1L) != CURLE_OK
        || curl_easy_setopt(curl.get(), CURLOPT_FOLLOWLOCATION, 0L) != CURLE_OK
        || curl_easy_setopt(curl.get(), CURLOPT_CONNECTTIMEOUT_MS, timeoutMs) != CURLE_OK
        || curl_easy_setopt(curl.get(), CURLOPT_TIMEOUT_MS, timeoutMs) != CURLE_OK)
    {
        res.failureKind = RealmFailureKind::Network;
        return res;
    }

    const CURLcode code = curl_easy_perform(curl.get());
    curl_easy_getinfo(curl.get(), CURLINFO_RESPONSE_CODE, &res.httpStatus);

    if (code == CURLE_OPERATION_TIMEDOUT)
    {
        res.failureKind = RealmFailureKind::Timeout;
        return res;
    }
    if (code != CURLE_OK)
    {
        res.failureKind = RealmFailureKind::Network;
        return res;
    }
    if (res.httpStatus >= 300 && res.httpStatus < 400)
    {
        res.failureKind = RealmFailureKind::Redirect;
        return res;
    }
    if (res.httpStatus < 200 || res.httpStatus >= 300)
    {
        res.failureKind = RealmFailureKind::Http;
        return res;
    }

    res.ok = true;
    return res;
}

RealmSessionCache& RealmSessionCache::Instance()
{
    static RealmSessionCache instance;
    return instance;
}

RealmKey RealmSessionCache::ActiveRealm() const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    return m_activeRealm;
}

uint16_t RealmSessionCache::ActiveConnectPort() const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    return m_activeConnectPort;
}

uint64_t RealmSessionCache::Generation() const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    return m_generation;
}

bool RealmSessionCache::IsCurrentGeneration(uint64_t generation) const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    return m_generation == generation;
}

void RealmSessionCache::SetClassicDirectMode(bool enabled)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    m_classicDirectMode = enabled;
}

bool RealmSessionCache::IsClassicDirectMode() const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    return m_classicDirectMode;
}

void RealmSessionCache::SetDiscovery(const SeasonsDiscoveryResult& discovery)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    m_discovery = discovery;
}

SeasonsDiscoveryResult RealmSessionCache::Discovery() const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    return m_discovery;
}

void RealmSessionCache::SetWebsiteData(RealmKey realm, const WebsiteDataSnapshot& snapshot)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    m_websiteCache[realm] = snapshot;
    m_dialable[realm] = snapshot.ok;
}

bool RealmSessionCache::ApplyWebsiteDataIfCurrent(uint64_t generation, RealmKey realm, const WebsiteDataSnapshot& snapshot)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (generation != m_generation || !snapshot.ok)
    {
        return false;
    }
    m_websiteCache[realm] = snapshot;
    m_dialable[realm] = true;
    return true;
}

std::optional<WebsiteDataSnapshot> RealmSessionCache::GetWebsiteData(RealmKey realm) const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    const auto it = m_websiteCache.find(realm);
    if (it != m_websiteCache.end())
    {
        return it->second;
    }
    return std::nullopt;
}

bool RealmSessionCache::CanDialConnectEndpoint(RealmKey realm) const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (realm == RealmKey::SeasonSix && m_classicDirectMode && !m_discovery.ok && m_dialable.find(realm) == m_dialable.end())
    {
        return true;
    }
    const auto dialIt = m_dialable.find(realm);
    if (dialIt == m_dialable.end() || !dialIt->second)
    {
        return false;
    }
    return CanDialRealm(m_discovery, realm);
}

bool RealmSessionCache::CanDialGameServer(int serverId) const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (m_activeRealm == RealmKey::SeasonSix && m_classicDirectMode && !m_discovery.ok
        && m_websiteCache.find(m_activeRealm) == m_websiteCache.end())
    {
        return true;
    }
    const auto dialIt = m_dialable.find(m_activeRealm);
    if (dialIt == m_dialable.end() || !dialIt->second)
    {
        return false;
    }
    const auto snapIt = m_websiteCache.find(m_activeRealm);
    if (snapIt == m_websiteCache.end() || !snapIt->second.ok)
    {
        return false;
    }
    const auto season = FindWorldSeasonForServerId(snapIt->second, serverId);
    if (!season.has_value())
    {
        return false;
    }
    const std::string expected = (m_activeRealm == RealmKey::SeasonNine) ? "s9" : "s6";
    return *season == expected;
}

bool RealmSessionCache::BeginServerConnectRequest(int serverId)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (m_activeRealm == RealmKey::SeasonSix && m_classicDirectMode && !m_discovery.ok
        && m_websiteCache.find(m_activeRealm) == m_websiteCache.end())
    {
        m_pendingServerId = serverId;
        m_pendingGeneration = m_generation;
        return true;
    }
    const auto dialIt = m_dialable.find(m_activeRealm);
    if (dialIt == m_dialable.end() || !dialIt->second)
    {
        m_pendingServerId = -1;
        m_pendingGeneration = 0;
        return false;
    }
    const auto snapIt = m_websiteCache.find(m_activeRealm);
    if (snapIt == m_websiteCache.end() || !snapIt->second.ok)
    {
        m_pendingServerId = -1;
        m_pendingGeneration = 0;
        return false;
    }
    const auto season = FindWorldSeasonForServerId(snapIt->second, serverId);
    const std::string expected = (m_activeRealm == RealmKey::SeasonNine) ? "s9" : "s6";
    if (!season.has_value() || *season != expected)
    {
        m_pendingServerId = -1;
        m_pendingGeneration = 0;
        return false;
    }
    m_pendingServerId = serverId;
    m_pendingGeneration = m_generation;
    return true;
}

bool RealmSessionCache::ConsumeValidPendingServerChoice(int* serverIdOut)
{
    if (serverIdOut != nullptr)
    {
        *serverIdOut = -1;
    }
    std::lock_guard<std::mutex> lock(m_mutex);
    const int serverId = m_pendingServerId;
    const uint64_t gen = m_pendingGeneration;
    m_pendingServerId = -1;
    m_pendingGeneration = 0;
    if (serverId < 0 || gen != m_generation)
    {
        return false;
    }
    if (m_activeRealm == RealmKey::SeasonSix && m_classicDirectMode && !m_discovery.ok
        && m_websiteCache.find(m_activeRealm) == m_websiteCache.end())
    {
        if (serverIdOut != nullptr)
        {
            *serverIdOut = serverId;
        }
        return true;
    }
    const auto dialIt = m_dialable.find(m_activeRealm);
    if (dialIt == m_dialable.end() || !dialIt->second)
    {
        return false;
    }
    const auto snapIt = m_websiteCache.find(m_activeRealm);
    if (snapIt == m_websiteCache.end() || !snapIt->second.ok)
    {
        return false;
    }
    const auto season = FindWorldSeasonForServerId(snapIt->second, serverId);
    const std::string expected = (m_activeRealm == RealmKey::SeasonNine) ? "s9" : "s6";
    const bool valid = season.has_value() && *season == expected;
    if (valid && serverIdOut != nullptr)
    {
        *serverIdOut = serverId;
    }
    return valid;
}

uint64_t RealmSessionCache::BeginRefresh(RealmKey targetRealm)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    m_dialable[targetRealm] = false;
    m_websiteCache.erase(targetRealm);
    return ++m_refreshOrder;
}

bool RealmSessionCache::CommitRefreshIfCurrent(uint64_t refreshOrder, uint64_t expectedGeneration, RealmKey targetRealm,
                                               const SeasonsDiscoveryResult& discovery,
                                               const WebsiteDataSnapshot& snapshot)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (refreshOrder != m_refreshOrder || expectedGeneration != m_generation)
    {
        return false;
    }
    if (!discovery.ok || !snapshot.ok || !CanDialRealm(discovery, targetRealm))
    {
        m_dialable[targetRealm] = false;
        return false;
    }
    m_discovery = discovery;
    m_websiteCache[targetRealm] = snapshot;
    m_dialable[targetRealm] = true;
    m_classicDirectMode = false;
    return true;
}

void RealmSessionCache::FailRefreshIfCurrent(uint64_t refreshOrder, uint64_t expectedGeneration, RealmKey targetRealm,
                                             const SeasonsDiscoveryResult* optionalDiscovery)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (refreshOrder != m_refreshOrder || expectedGeneration != m_generation)
    {
        return;
    }
    m_dialable[targetRealm] = false;
    m_websiteCache.erase(targetRealm);
    if (optionalDiscovery != nullptr)
    {
        m_discovery = *optionalDiscovery;
    }
}

void RealmSessionCache::SwitchRealm(RealmKey realm, uint16_t connectPort)
{
    bool resetS9 = false;
    {
        std::lock_guard<std::mutex> lock(m_mutex);
        if (m_activeRealm != realm || m_activeConnectPort != connectPort)
        {
            ++m_generation;
            ++m_refreshOrder;
            m_websiteCache.clear();
            m_dialable.clear();
            m_classicDirectMode = false;
            m_pendingServerId = -1;
            m_pendingGeneration = 0;
            resetS9 = true;
        }
        m_activeRealm = realm;
        m_activeConnectPort = connectPort;
    }
    if (resetS9)
    {
        SeasonNineClientState::Instance().Reset();
    }
}

void RealmSessionCache::ClearAll()
{
    {
        std::lock_guard<std::mutex> lock(m_mutex);
        ++m_generation;
        ++m_refreshOrder;
        m_websiteCache.clear();
        m_dialable.clear();
        m_discovery = {};
        m_classicDirectMode = true;
        m_activeRealm = RealmKey::SeasonSix;
        m_activeConnectPort = 44406;
        m_pendingServerId = -1;
        m_pendingGeneration = 0;
    }
    SeasonNineClientState::Instance().Reset();
}

} // namespace GameLogic::SeasonNine
