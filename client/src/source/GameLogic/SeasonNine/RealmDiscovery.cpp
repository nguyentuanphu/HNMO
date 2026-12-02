#include "stdafx.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include "GameLogic/SeasonNine/SeasonNineClientState.h"

#include "json.hpp"
#include <curl/curl.h>

#include <mutex>
#include <set>

namespace GameLogic::SeasonNine
{
namespace
{
using nlohmann::json;

std::optional<uint16_t> ParseValidPort(const json& value, bool& badPort)
{
    badPort = false;
    if (value.is_null() || (value.is_boolean() && !value.get<bool>()))
    {
        return std::nullopt;
    }
    if (!value.is_number_integer())
    {
        badPort = true;
        return std::nullopt;
    }
    const int64_t raw = value.get<int64_t>();
    if (raw < 1 || raw > 65535)
    {
        badPort = true;
        return std::nullopt;
    }
    return static_cast<uint16_t>(raw);
}

size_t CurlWriteToString(void* ptr, size_t size, size_t nmemb, void* userdata)
{
    const size_t bytes = size * nmemb;
    auto* out = static_cast<std::string*>(userdata);
    out->append(static_cast<const char*>(ptr), bytes);
    return bytes;
}

void EnsureCurlGlobalInit()
{
    static std::once_flag flag;
    std::call_once(flag, [] { curl_global_init(CURL_GLOBAL_DEFAULT); });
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

SeasonsDiscoveryResult ParseSeasonsJson(std::string_view jsonText)
{
    SeasonsDiscoveryResult result;
    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        result.errorKind = RealmFailureKind::BadJson;
        result.s6 = {RealmState::Unknown, 0, RealmFailureKind::BadJson, 0};
        result.s9 = {RealmState::Unknown, 0, RealmFailureKind::BadJson, 0};
        result.arena = {RealmState::Unknown, 0, RealmFailureKind::BadJson, 0};
        return result;
    }

    if (!parsed.contains("connect") || !parsed["connect"].is_object())
    {
        result.errorKind = RealmFailureKind::BadSchema;
        result.s6 = {RealmState::Unknown, 0, RealmFailureKind::BadSchema, 0};
        result.s9 = {RealmState::Unknown, 0, RealmFailureKind::BadSchema, 0};
        result.arena = {RealmState::Unknown, 0, RealmFailureKind::BadSchema, 0};
        return result;
    }

    const json& connect = parsed["connect"];
    auto parseRealm = [&](const char* key, bool flagEnabled) -> RealmObservation {
        if (!flagEnabled || !connect.contains(key))
        {
            return {RealmState::Disabled, 0, RealmFailureKind::None, 0};
        }
        bool badPort = false;
        const auto port = ParseValidPort(connect[key], badPort);
        if (badPort)
        {
            return {RealmState::Unknown, 0, RealmFailureKind::BadPort, 0};
        }
        if (!port.has_value())
        {
            return {RealmState::Disabled, 0, RealmFailureKind::None, 0};
        }
        return {RealmState::Active, *port, RealmFailureKind::None, 0};
    };

    const bool s6Enabled = parsed.value("s6", true);
    const bool s9Enabled = parsed.value("s9", true);
    const bool arenaEnabled = parsed.value("arena", true);

    result.s6 = parseRealm("s6", s6Enabled);
    result.s9 = parseRealm("s9", s9Enabled);
    result.arena = parseRealm("arena", arenaEnabled);

    auto markBadIfDuplicate = [&](RealmObservation& obs, std::set<uint16_t>& seen, std::set<uint16_t>& dupes) {
        if (obs.state == RealmState::Active)
        {
            if (!seen.insert(obs.port).second)
            {
                dupes.insert(obs.port);
            }
        }
    };

    std::set<uint16_t> seenPorts;
    std::set<uint16_t> dupPorts;
    markBadIfDuplicate(result.s6, seenPorts, dupPorts);
    markBadIfDuplicate(result.s9, seenPorts, dupPorts);
    markBadIfDuplicate(result.arena, seenPorts, dupPorts);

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
        return result;
    }

    if (result.s6.reason == RealmFailureKind::BadPort || result.s9.reason == RealmFailureKind::BadPort
        || result.arena.reason == RealmFailureKind::BadPort)
    {
        result.errorKind = RealmFailureKind::BadPort;
        return result;
    }

    result.ok = true;
    return result;
}

WebsiteDataSnapshot ParseWebsiteDataJson(std::string_view jsonText)
{
    WebsiteDataSnapshot snapshot;
    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        return snapshot;
    }

    snapshot.updatedAt = parsed.value("updatedAt", std::string{});
    std::set<std::string> seenWorldIds;
    if (parsed.contains("worlds") && parsed["worlds"].is_array())
    {
        for (const auto& w : parsed["worlds"])
        {
            if (!w.is_object())
            {
                continue;
            }
            WebsiteWorldInfo info;
            info.worldId = w.value("worldId", std::string{});
            if (!info.worldId.empty() && !seenWorldIds.insert(info.worldId).second)
            {
                return WebsiteDataSnapshot{};
            }
            info.season = w.value("season", std::string{});
            info.seasonBadge = w.value("seasonBadge", std::string{});
            info.nameEn = w.value("nameEn", std::string{});
            info.nameVi = w.value("nameVi", std::string{});
            info.isRunning = w.value("isRunning", false);
            info.isOpen = w.value("isOpen", false);
            info.experienceMultiplier = w.value("experienceMultiplier", 1.0);
            info.totalPlayers = w.value("totalPlayers", 0);
            info.totalCapacity = w.value("totalCapacity", 0);
            if (w.contains("servers") && w["servers"].is_array())
            {
                for (const auto& ws : w["servers"])
                {
                    if (ws.is_object() && ws.contains("id") && ws["id"].is_number_integer())
                    {
                        info.serverIds.push_back(ws["id"].get<int>());
                    }
                }
            }
            snapshot.worlds.push_back(std::move(info));
        }
    }

    std::set<int> seenServerIds;
    if (parsed.contains("servers") && parsed["servers"].is_array())
    {
        for (const auto& s : parsed["servers"])
        {
            if (!s.is_object())
            {
                continue;
            }
            WebsiteServerInfo srv;
            srv.id = s.value("id", 0);
            if (!seenServerIds.insert(srv.id).second)
            {
                return WebsiteDataSnapshot{};
            }
            srv.players = s.value("players", 0);
            srv.capacity = s.value("capacity", 0);
            srv.isRunning = s.value("isRunning", true);
            srv.experienceRate = s.value("experienceRate", 1.0);
            srv.masterExperienceRate = s.value("masterExperienceRate", 1.0);
            srv.maximumLevel = s.value("maximumLevel", 400);
            srv.maximumMasterLevel = s.value("maximumMasterLevel", 200);
            srv.maximumPartySize = s.value("maximumPartySize", 5);
            srv.maximumCharactersPerAccount = s.value("maximumCharactersPerAccount", 5);
            snapshot.servers.push_back(srv);
        }
    }

    snapshot.ok = true;
    return snapshot;
}

std::string BuildWebBaseUrl(std::string_view host, int webPort)
{
    const std::string_view cleanHost = host.empty() ? std::string_view("localhost") : host;
    const int validPort = (webPort >= 1 && webPort <= 65535) ? webPort : 8080;
    return "http://" + std::string(cleanHost) + ":" + std::to_string(validPort);
}

bool CanDialRealm(const SeasonsDiscoveryResult& discovery, RealmKey realm)
{
    const auto& obs = discovery.For(realm);
    return obs.state == RealmState::Active && obs.port > 0;
}

std::optional<std::string> FindWorldSeasonForServerId(const WebsiteDataSnapshot& snapshot, int serverId)
{
    std::optional<std::string> matched;
    for (const auto& world : snapshot.worlds)
    {
        for (int id : world.serverIds)
        {
            if (id == serverId)
            {
                if (matched.has_value() && *matched != world.season)
                {
                    return std::nullopt; // conflicting worlds claim the same server ID
                }
                matched = world.season;
                break;
            }
        }
    }
    return matched;
}

bool RefreshRealmMetadata(const std::string& host, int webPort, RealmKey targetRealm)
{
    auto& cache = RealmSessionCache::Instance();
    const uint64_t gen = cache.Generation();
    const std::string base = BuildWebBaseUrl(host, webPort);

    const HttpFetchResult seasonsResp = FetchHttpJson(base + "/data/seasons.json", 2500);
    if (!seasonsResp.ok || !cache.IsCurrentGeneration(gen))
    {
        return false;
    }

    const SeasonsDiscoveryResult discovery = ParseSeasonsJson(seasonsResp.body);
    if (!cache.IsCurrentGeneration(gen))
    {
        return false;
    }
    cache.SetDiscovery(discovery);
    if (!CanDialRealm(discovery, targetRealm))
    {
        return false;
    }

    const std::string dataPath = (targetRealm == RealmKey::SeasonNine) ? "/website/data/s9" : "/website/data";
    const HttpFetchResult dataResp = FetchHttpJson(base + dataPath, 2500);
    if (!dataResp.ok || !cache.IsCurrentGeneration(gen))
    {
        return false;
    }
    const WebsiteDataSnapshot snapshot = ParseWebsiteDataJson(dataResp.body);
    if (!snapshot.ok)
    {
        return false;
    }
    return cache.ApplyWebsiteDataIfCurrent(gen, targetRealm, snapshot);
}

HttpFetchResult FetchHttpJson(const std::string& url, long timeoutMs)
{
    HttpFetchResult res;
    EnsureCurlGlobalInit();
    CURL* curl = curl_easy_init();
    if (curl == nullptr)
    {
        res.failureKind = RealmFailureKind::Network;
        return res;
    }

    curl_easy_setopt(curl, CURLOPT_URL, url.c_str());
    curl_easy_setopt(curl, CURLOPT_WRITEFUNCTION, &CurlWriteToString);
    curl_easy_setopt(curl, CURLOPT_WRITEDATA, &res.body);
    curl_easy_setopt(curl, CURLOPT_NOSIGNAL, 1L);
    curl_easy_setopt(curl, CURLOPT_FOLLOWLOCATION, 1L);
    curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT_MS, timeoutMs);
    curl_easy_setopt(curl, CURLOPT_TIMEOUT_MS, timeoutMs);

    const CURLcode code = curl_easy_perform(curl);
    curl_easy_getinfo(curl, CURLINFO_RESPONSE_CODE, &res.httpStatus);
    curl_easy_cleanup(curl);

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

void RealmSessionCache::SetDiscovery(const SeasonsDiscoveryResult& discovery)
{
    m_discovery = discovery;
}

const WebsiteDataSnapshot* FindInMap(const std::map<RealmKey, WebsiteDataSnapshot>& map, RealmKey realm)
{
    const auto it = map.find(realm);
    return it != map.end() ? &it->second : nullptr;
}

void RealmSessionCache::SetWebsiteData(RealmKey realm, const WebsiteDataSnapshot& snapshot)
{
    m_websiteCache[realm] = snapshot;
}

bool RealmSessionCache::ApplyWebsiteDataIfCurrent(uint64_t generation, RealmKey realm, const WebsiteDataSnapshot& snapshot)
{
    if (generation != m_generation)
    {
        return false;
    }
    m_websiteCache[realm] = snapshot;
    return true;
}

std::optional<WebsiteDataSnapshot> RealmSessionCache::GetWebsiteData(RealmKey realm) const
{
    if (const auto* found = FindInMap(m_websiteCache, realm))
    {
        return *found;
    }
    return std::nullopt;
}

void RealmSessionCache::SwitchRealm(RealmKey realm, uint16_t connectPort)
{
    if (m_activeRealm != realm || m_activeConnectPort != connectPort)
    {
        ++m_generation;
        m_websiteCache.clear();
        SeasonNineClientState::Instance().Reset();
    }
    m_activeRealm = realm;
    m_activeConnectPort = connectPort;
}

void RealmSessionCache::ClearAll()
{
    ++m_generation;
    m_websiteCache.clear();
    m_discovery = {};
    SeasonNineClientState::Instance().Reset();
}

} // namespace GameLogic::SeasonNine
