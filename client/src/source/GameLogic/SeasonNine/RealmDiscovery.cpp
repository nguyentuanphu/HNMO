#include "stdafx.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include "Core/Globals/_define.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "Core/Platform/WindowTitle.h"

#include "json.hpp"
#include <curl/curl.h>

#include <cctype>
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

struct BoundedBody
{
    std::string* out = nullptr;
    size_t limit = 0;
    bool overflowed = false;
};

size_t CurlWriteToString(void* ptr, size_t size, size_t nmemb, void* userdata) noexcept
{
    try
    {
        if (ptr == nullptr || userdata == nullptr || size == 0 || nmemb == 0)
        {
            return 0;
        }
        auto* body = static_cast<BoundedBody*>(userdata);
        if (nmemb > std::numeric_limits<size_t>::max() / size)
        {
            body->overflowed = true;
            return 0;
        }
        const size_t bytes = size * nmemb;
        if (bytes > body->limit || body->out->size() > body->limit - bytes)
        {
            // Returning less than `bytes` aborts the transfer (CURLE_WRITE_ERROR): nothing past the limit is kept.
            body->overflowed = true;
            return 0;
        }
        body->out->append(static_cast<const char*>(ptr), bytes);
        return bytes;
    }
    catch (...)
    {
        return 0;
    }
}

int CurlCancelProgress(void* clientp, curl_off_t, curl_off_t, curl_off_t, curl_off_t) noexcept
{
    const auto* cancelFlag = static_cast<const std::atomic<bool>*>(clientp);
    return (cancelFlag != nullptr && cancelFlag->load(std::memory_order_relaxed)) ? 1 : 0;
}

bool UrlHasScheme(const std::string& url, std::string_view scheme)
{
    const std::string prefix = std::string(scheme) + "://";
    if (url.size() < prefix.size())
    {
        return false;
    }
    for (size_t i = 0; i < prefix.size(); ++i)
    {
        if (std::tolower(static_cast<unsigned char>(url[i])) != prefix[i])
        {
            return false;
        }
    }
    return true;
}

bool IsTlsFailure(CURLcode code)
{
    switch (code)
    {
    case CURLE_SSL_CONNECT_ERROR:
    case CURLE_PEER_FAILED_VERIFICATION:
    case CURLE_SSL_CERTPROBLEM:
    case CURLE_SSL_CIPHER:
    case CURLE_SSL_CACERT_BADFILE:
    case CURLE_SSL_ISSUER_ERROR:
    case CURLE_SSL_INVALIDCERTSTATUS:
    case CURLE_SSL_PINNEDPUBKEYNOTMATCH:
    case CURLE_SSL_CRL_BADFILE:
    case CURLE_USE_SSL_FAILED:
        return true;
    default:
        return false;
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
    result.classic = {RealmState::Unknown, 0, kind, 0};
    result.arena = {RealmState::Unknown, 0, kind, 0};
}
} // namespace

const RealmObservation& SeasonsDiscoveryResult::For(RealmKey key) const
{
    switch (key)
    {
    case RealmKey::SeasonNine:
        return s9;
    case RealmKey::Classic:
        return classic;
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
    if (jsonText.size() > kMaxMetadataBodyBytes)
    {
        result.errorPath = "$";
        MarkAllUnknown(result, RealmFailureKind::TooLarge);
        return result;
    }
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
        bool arenaEnabled = false;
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
        bool classicEnabled = false;
        if (const auto classicIt = parsed.find("classic"); classicIt != parsed.end())
        {
            if (!classicIt->is_boolean())
            {
                result.errorPath = "classic";
                MarkAllUnknown(result, RealmFailureKind::BadSchema);
                return result;
            }
            classicEnabled = classicIt->get<bool>();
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
        result.classic = parseRealm("classic", classicEnabled, false);
        result.arena = parseRealm("arena", arenaEnabled, true);

        if (result.s6.reason == RealmFailureKind::BadSchema || result.s9.reason == RealmFailureKind::BadSchema
            || result.classic.reason == RealmFailureKind::BadSchema
            || result.arena.reason == RealmFailureKind::BadSchema)
        {
            result.errorKind = RealmFailureKind::BadSchema;
            return result;
        }
        if (result.s6.reason == RealmFailureKind::BadPort || result.s9.reason == RealmFailureKind::BadPort
            || result.classic.reason == RealmFailureKind::BadPort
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
        checkDupe(result.classic, true);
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
            applyDupe(result.classic);
            applyDupe(result.arena);
            result.errorKind = RealmFailureKind::DuplicatePort;
            result.errorPath = "connect";
            return result;
        }

        if (const auto chatIt = parsed.find("chat"); chatIt != parsed.end() && chatIt->is_object())
        {
            const json& chat = *chatIt;
            auto parseChatPort = [&](const char* key, RealmObservation& obs) {
                const auto it = chat.find(key);
                if (it == chat.end())
                {
                    return;
                }
                RealmFailureKind chatPortErr = RealmFailureKind::None;
                const auto chatPort = ParseValidPort(*it, chatPortErr);
                if (chatPortErr == RealmFailureKind::None && chatPort.has_value())
                {
                    obs.chatPort = *chatPort;
                }
            };
            parseChatPort("s6", result.s6);
            parseChatPort("s9", result.s9);
            parseChatPort("classic", result.classic);
            parseChatPort("arena", result.arena);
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

    if (jsonText.size() > kMaxMetadataBodyBytes)
    {
        return fail(RealmFailureKind::TooLarge, "$");
    }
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
                || (info.season != "s6" && info.season != "s9" && info.season != "arena" && info.season != "classic"))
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
                                       snapshot.errorPath)
                || !ReadOptionalBool(s, "vipOnly", false, srv.vipOnly, sPrefix, snapshot.errorPath)
                || !ReadOptionalBool(s, "pvpEnabled", true, srv.pvpEnabled, sPrefix, snapshot.errorPath))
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
    return realm == RealmKey::SeasonSix || realm == RealmKey::SeasonNine || realm == RealmKey::Classic ||
           realm == RealmKey::Arena;
}

std::vector<RealmKey> RealmTabsToShow(const SeasonsDiscoveryResult& discovery)
{
    std::vector<RealmKey> tabs;
    if (!discovery.ok)
    {
        return tabs;
    }
    for (const RealmKey realm : {RealmKey::SeasonSix, RealmKey::SeasonNine, RealmKey::Arena, RealmKey::Classic})
    {
        if (!IsRealmSupportedOnDesktop(realm))
        {
            continue;
        }
        if (realm == RealmKey::SeasonSix && discovery.s6.state == RealmState::Disabled)
        {
            continue;
        }
        if (realm == RealmKey::SeasonNine && discovery.s9.state == RealmState::Disabled)
        {
            continue;
        }
        // Only advertise Classic when the host actually enabled it.
        if (realm == RealmKey::Classic && discovery.classic.state != RealmState::Active)
        {
            continue;
        }
        // Only advertise Arena when the host actually enabled it.
        if (realm == RealmKey::Arena && discovery.arena.state != RealmState::Active)
        {
            continue;
        }
        tabs.push_back(realm);
    }
    return tabs;
}

std::optional<RealmKey> PreferredDesktopRealm(const SeasonsDiscoveryResult& discovery)
{
    if (CanDialRealm(discovery, RealmKey::SeasonSix))
    {
        return RealmKey::SeasonSix;
    }
    if (CanDialRealm(discovery, RealmKey::SeasonNine))
    {
        return RealmKey::SeasonNine;
    }
    if (CanDialRealm(discovery, RealmKey::Classic))
    {
        return RealmKey::Classic;
    }
    if (CanDialRealm(discovery, RealmKey::Arena))
    {
        return RealmKey::Arena;
    }
    return std::nullopt;
}

std::optional<RealmKey> FindRealmOfConnectPort(const SeasonsDiscoveryResult& discovery, uint16_t connectPort)
{
    if (connectPort == 0)
    {
        return std::nullopt;
    }
    for (const RealmKey realm : {RealmKey::SeasonSix, RealmKey::SeasonNine, RealmKey::Classic, RealmKey::Arena})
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

std::string_view SeasonKeyForRealm(RealmKey realm)
{
    switch (realm)
    {
    case RealmKey::SeasonNine:
        return "s9";
    case RealmKey::Arena:
        return "arena";
    case RealmKey::Classic:
        return "classic";
    case RealmKey::SeasonSix:
    default:
        return "s6";
    }
}

uint16_t DefaultChatPortForRealm(std::string_view realmKey)
{
    constexpr uint16_t kDefaultChatServerPortBase = 45980;
    if (realmKey == "s9")
    {
        return static_cast<uint16_t>(kDefaultChatServerPortBase + 100);
    }
    if (realmKey == "arena")
    {
        return static_cast<uint16_t>(kDefaultChatServerPortBase + 200);
    }
    if (realmKey == "classic")
    {
        return static_cast<uint16_t>(kDefaultChatServerPortBase + 300);
    }
    return kDefaultChatServerPortBase;
}

std::string_view WebsiteDataPathForRealm(RealmKey realm)
{
    switch (realm)
    {
    case RealmKey::SeasonNine:
        return "/website/data/s9";
    case RealmKey::Arena:
        return "/website/data/arena";
    case RealmKey::Classic:
        return "/website/data/classic";
    case RealmKey::SeasonSix:
    default:
        return "/website/data";
    }
}

std::string ResolveWebsiteWorldName(const WebsiteWorldInfo& world, std::string_view locale)
{
    auto trim = [](std::string_view text) -> std::string_view {
        while (!text.empty() && (text.front() == ' ' || text.front() == '\t' || text.front() == '\r' || text.front() == '\n'))
            text.remove_prefix(1);
        while (!text.empty() && (text.back() == ' ' || text.back() == '\t' || text.back() == '\r' || text.back() == '\n'))
            text.remove_suffix(1);
        return text;
    };
    const bool isVi = locale.size() >= 2
        && (locale[0] == 'v' || locale[0] == 'V')
        && (locale[1] == 'i' || locale[1] == 'I');
    const std::string_view nameEn = trim(world.nameEn);
    const std::string_view nameVi = trim(world.nameVi);
    if (isVi)
    {
        return std::string(!nameVi.empty() ? nameVi : nameEn);
    }
    return std::string(nameEn);
}

std::map<int, std::string> BuildHostWorldGroupNames(const WebsiteDataSnapshot& snapshot,
                                                    std::string_view locale,
                                                    std::string_view preferredSeason)
{
    std::map<int, std::string> result;
    if (!snapshot.ok)
    {
        return result;
    }

    auto collectPass = [&](bool onlyPreferred) {
        for (const auto& world : snapshot.worlds)
        {
            const bool matchesSeason = preferredSeason.empty() || world.season == preferredSeason;
            if (onlyPreferred && !matchesSeason)
            {
                continue;
            }
            const std::string resolved = ResolveWebsiteWorldName(world, locale);
            for (const int serverId : world.serverIds)
            {
                if (serverId < 0)
                {
                    continue;
                }
                const int groupId = serverId / MAX_SERVER_PER_GROUP;
                const auto existing = result.find(groupId);
                if (existing == result.end())
                {
                    result.emplace(groupId, resolved);
                }
                else if (existing->second.empty() && !resolved.empty())
                {
                    existing->second = resolved;
                }
            }
        }
    };

    if (!preferredSeason.empty())
    {
        collectPass(true);
    }
    collectPass(false);
    return result;
}

bool RefreshRealmMetadata(const MetadataEndpoint& endpoint, RealmKey targetRealm, RealmFailureKind* outErrorKind)
{
    return RefreshRealmMetadataWithFetcher(endpoint, targetRealm, MakeMetadataFetcher(endpoint), 0, outErrorKind,
                                           nullptr);
}

bool IsWebsiteUnreachableFailure(RealmFailureKind kind, int httpStatus)
{
    if (kind == RealmFailureKind::Http)
    {
        return httpStatus == 502 || httpStatus == 503 || httpStatus == 504 ||
               (httpStatus >= 520 && httpStatus <= 529);
    }
    switch (kind)
    {
    case RealmFailureKind::Timeout:
    case RealmFailureKind::Network:
    case RealmFailureKind::Tls:
    case RealmFailureKind::BadConfig:
        return true;
    default:
        return false;
    }
}

bool RefreshRealmMetadataWithFetcher(const MetadataEndpoint& endpoint, RealmKey targetRealm,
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
        // Defensive guard for unsupported realm values: no network request, cache stays intact.
        setErr(RealmFailureKind::Unsupported, "targetRealm");
        return false;
    }

    auto& cache = RealmSessionCache::Instance();
    const uint64_t expectedGen = cache.Generation();
    const uint64_t order = cache.BeginRefresh(targetRealm);
    if (!endpoint.ok)
    {
        // Refused settings (http to a remote host, a bad host or port, a missing CA file): nothing is requested.
        // In direct mode with no discovery yet, leave ConnectServer login open so F5 59 can drive the realm.
        cache.FailRefreshIfCurrent(order, expectedGen, targetRealm, nullptr, /*websiteUnreachable=*/true);
        setErr(RealmFailureKind::BadConfig, "endpoint");
        return false;
    }
    const std::string base = endpoint.BaseUrl();

    const HttpFetchResult seasonsResp = fetcher(base + "/data/seasons.json", 2500);
    if (!seasonsResp.ok)
    {
        const RealmFailureKind errKind =
            seasonsResp.failureKind != RealmFailureKind::None ? seasonsResp.failureKind : RealmFailureKind::Network;
        cache.FailRefreshIfCurrent(order, expectedGen, targetRealm, nullptr,
                                   IsWebsiteUnreachableFailure(errKind, seasonsResp.httpStatus));
        setErr(errKind, "/data/seasons.json");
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

    const std::string dataPath(WebsiteDataPathForRealm(targetRealm));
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

    const std::string_view expectedSeason = SeasonKeyForRealm(targetRealm);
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

HttpFetchResult FetchMetadataJson(const std::string& url, const MetadataTransportPolicy& policy,
                                  const std::atomic<bool>* cancelFlag)
{
    HttpFetchResult res;
    if (policy.allowedProtocol.empty() || !UrlHasScheme(url, policy.allowedProtocol))
    {
        // An https endpoint never sends an http request, and the reverse: refused before any connection.
        res.failureKind = RealmFailureKind::SchemeRefused;
        return res;
    }

    EnsureCurlGlobalInit();
    CurlHandle curl(curl_easy_init());
    if (!curl)
    {
        res.failureKind = RealmFailureKind::Network;
        return res;
    }

    BoundedBody body{&res.body, policy.maxBodyBytes, false};
    char errorBuffer[CURL_ERROR_SIZE] = {};
    CURL* h = curl.get();
    const bool isHttp = policy.allowedProtocol == "http";
    bool optionsOk =
        curl_easy_setopt(h, CURLOPT_URL, url.c_str()) == CURLE_OK
#if LIBCURL_VERSION_NUM >= 0x075500
        && curl_easy_setopt(h, CURLOPT_PROTOCOLS_STR, policy.allowedProtocol.c_str()) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_REDIR_PROTOCOLS_STR, policy.allowedProtocol.c_str()) == CURLE_OK
#else
        && curl_easy_setopt(h, CURLOPT_PROTOCOLS, isHttp ? CURLPROTO_HTTP : CURLPROTO_HTTPS) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_REDIR_PROTOCOLS, isHttp ? CURLPROTO_HTTP : CURLPROTO_HTTPS) == CURLE_OK
#endif
        && curl_easy_setopt(h, CURLOPT_SSL_VERIFYPEER, policy.verifyPeer ? 1L : 0L) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_SSL_VERIFYHOST, policy.verifyHost) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_SSLVERSION, static_cast<long>(CURL_SSLVERSION_TLSv1_2)) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_FOLLOWLOCATION, policy.followRedirects ? 1L : 0L) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_MAXREDIRS, policy.maxRedirects) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_CONNECTTIMEOUT_MS, policy.connectTimeoutMs) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_TIMEOUT_MS, policy.totalTimeoutMs) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_MAXFILESIZE_LARGE, static_cast<curl_off_t>(policy.maxBodyBytes)) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_WRITEFUNCTION, &CurlWriteToString) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_WRITEDATA, &body) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_NOSIGNAL, 1L) == CURLE_OK
        && curl_easy_setopt(h, CURLOPT_ERRORBUFFER, errorBuffer) == CURLE_OK;
    if (optionsOk && !policy.caFile.empty())
    {
        optionsOk = curl_easy_setopt(h, CURLOPT_CAINFO, policy.caFile.c_str()) == CURLE_OK;
#ifdef CURLSSLOPT_REVOKE_BEST_EFFORT
        if (optionsOk && policy.revocationBestEffort)
        {
            optionsOk = curl_easy_setopt(h, CURLOPT_SSL_OPTIONS, static_cast<long>(CURLSSLOPT_REVOKE_BEST_EFFORT))
                        == CURLE_OK;
        }
#endif
    }
    if (optionsOk && isHttp)
    {
        // Loopback dev mode: the request never goes through a proxy, so plain HTTP never leaves this computer.
        optionsOk = curl_easy_setopt(h, CURLOPT_PROXY, "") == CURLE_OK;
    }
    if (optionsOk && cancelFlag != nullptr)
    {
        optionsOk = curl_easy_setopt(h, CURLOPT_NOPROGRESS, 0L) == CURLE_OK
                    && curl_easy_setopt(h, CURLOPT_XFERINFOFUNCTION, &CurlCancelProgress) == CURLE_OK
                    && curl_easy_setopt(h, CURLOPT_XFERINFODATA, cancelFlag) == CURLE_OK;
    }
    if (!optionsOk)
    {
        // An option this libcurl refuses (an old build without TLS 1.2, say) is a failure, never a weaker request.
        res.failureKind = RealmFailureKind::Tls;
        return res;
    }

    const CURLcode code = curl_easy_perform(h);
    curl_easy_getinfo(h, CURLINFO_RESPONSE_CODE, &res.httpStatus);
    if (code != CURLE_OK)
    {
        res.detail = errorBuffer[0] != '\0' ? std::string(errorBuffer) : std::string(curl_easy_strerror(code));
    }

    if (body.overflowed || code == CURLE_FILESIZE_EXCEEDED)
    {
        res.body.clear();
        res.failureKind = RealmFailureKind::TooLarge;
        return res;
    }
    if (code == CURLE_OPERATION_TIMEDOUT)
    {
        res.failureKind = RealmFailureKind::Timeout;
        return res;
    }
    if (code == CURLE_UNSUPPORTED_PROTOCOL)
    {
        res.failureKind = RealmFailureKind::SchemeRefused;
        return res;
    }
    if (IsTlsFailure(code))
    {
        res.failureKind = RealmFailureKind::Tls;
        return res;
    }
    if (code != CURLE_OK)
    {
        res.failureKind = RealmFailureKind::Network;
        return res;
    }
    if (res.httpStatus >= 300 && res.httpStatus < 400)
    {
        res.body.clear();
        res.failureKind = RealmFailureKind::Redirect;
        return res;
    }
    if (res.httpStatus < 200 || res.httpStatus >= 300)
    {
        res.body.clear();
        res.failureKind = RealmFailureKind::Http;
        return res;
    }

    res.ok = true;
    return res;
}

HttpGetFn MakeMetadataFetcher(const MetadataEndpoint& endpoint)
{
    return MakeAssetFetcher(endpoint, kMaxMetadataBodyBytes);
}

HttpGetFn MakeCancelableMetadataFetcher(const MetadataEndpoint& endpoint,
                                        std::shared_ptr<const std::atomic<bool>> cancelFlag)
{
    return [endpoint, cancelFlag = std::move(cancelFlag)](const std::string& url, long timeoutMs) -> HttpFetchResult {
        if (cancelFlag && cancelFlag->load(std::memory_order_relaxed))
        {
            HttpFetchResult cancelled;
            cancelled.failureKind = RealmFailureKind::Network;
            return cancelled;
        }
        if (!endpoint.ok)
        {
            HttpFetchResult refused;
            refused.failureKind = RealmFailureKind::BadConfig;
            return refused;
        }
        auto policy = BuildMetadataTransportPolicy(endpoint, timeoutMs);
        return FetchMetadataJson(url, policy, cancelFlag.get());
    };
}

HttpGetFn MakeAssetFetcher(const MetadataEndpoint& endpoint, std::size_t maxBodyBytes)
{
    return [endpoint, maxBodyBytes](const std::string& url, long timeoutMs) -> HttpFetchResult {
        if (!endpoint.ok)
        {
            HttpFetchResult refused;
            refused.failureKind = RealmFailureKind::BadConfig;
            return refused;
        }
        auto policy = BuildMetadataTransportPolicy(endpoint, timeoutMs);
        policy.maxBodyBytes = maxBodyBytes;
        return FetchMetadataJson(url, policy);
    };
}

std::string DescribeMetadataFailure(RealmFailureKind kind)
{
    switch (kind)
    {
    case RealmFailureKind::None:
        return {};
    case RealmFailureKind::Tls:
        return "HTTPS to the server failed: the certificate is not trusted, has another name, or TLS is older than 1.2. "
               "Nothing was sent over plain HTTP. / Kết nối HTTPS tới server thất bại: chứng chỉ không được tin cậy, "
               "sai tên, hoặc TLS cũ hơn 1.2. Không có gì được gửi qua HTTP thường.";
    case RealmFailureKind::SchemeRefused:
        return "The server's address uses a scheme this client refuses (only https). / Địa chỉ server dùng giao thức "
               "mà máy khách từ chối (chỉ chấp nhận https).";
    case RealmFailureKind::BadConfig:
        return "client.ini WebScheme, WebPort, WebCaFile or the server address is refused. / WebScheme, WebPort, "
               "WebCaFile hoặc địa chỉ server trong client.ini bị từ chối.";
    case RealmFailureKind::TooLarge:
        return "The server sent more data than a server list can be; it was refused. / Server gửi dữ liệu lớn hơn "
               "mức cho phép của danh sách server; dữ liệu bị từ chối.";
    case RealmFailureKind::Timeout:
        return "The server did not answer in time. / Server không trả lời kịp.";
    case RealmFailureKind::Redirect:
        return "The server answered with a redirect, which this client never follows. / Server trả về chuyển hướng, "
               "máy khách không bao giờ đi theo.";
    case RealmFailureKind::Network:
    case RealmFailureKind::Http:
        return "The server's realm list could not be read. / Không đọc được danh sách realm của server.";
    default:
        return "The server's realm list is invalid and was refused. / Danh sách realm của server không hợp lệ và bị "
               "từ chối.";
    }
}

RealmSessionCache& RealmSessionCache::Instance()
{
    static RealmSessionCache instance;
    return instance;
}

uint16_t ActivateRealmOfConnectPort(const SeasonsDiscoveryResult& discovery, uint16_t connectPort)
{
    if (!discovery.ok)
    {
        return connectPort;
    }
    auto& cache = RealmSessionCache::Instance();
    std::optional<RealmKey> realm = FindRealmOfConnectPort(discovery, connectPort);
    uint16_t port = connectPort;
    if (!realm)
    {
        realm = PreferredDesktopRealm(discovery);
        if (realm)
        {
            port = discovery.For(*realm).port;
        }
    }
    if (realm)
    {
        cache.SwitchRealm(*realm, port);
    }
    cache.SetDiscovery(discovery);
    return port;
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

uint16_t RealmSessionCache::ActiveChatPort() const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    const auto& obs = m_discovery.For(m_activeRealm);
    if (obs.chatPort > 0)
    {
        return obs.chatPort;
    }
    return DefaultChatPortForRealm(SeasonKeyForRealm(m_activeRealm));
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
    if (m_classicDirectMode && !m_discovery.ok && realm == m_activeRealm && m_dialable.find(realm) == m_dialable.end())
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
    if (m_classicDirectMode && !m_discovery.ok && m_websiteCache.find(m_activeRealm) == m_websiteCache.end() &&
        m_dialable.find(m_activeRealm) == m_dialable.end())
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
    const std::string_view expected = SeasonKeyForRealm(m_activeRealm);
    return *season == expected;
}

bool RealmSessionCache::BeginServerConnectRequest(int serverId)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (m_classicDirectMode && !m_discovery.ok && m_websiteCache.find(m_activeRealm) == m_websiteCache.end() &&
        m_dialable.find(m_activeRealm) == m_dialable.end())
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
    const std::string_view expected = SeasonKeyForRealm(m_activeRealm);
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
    if (m_classicDirectMode && !m_discovery.ok && m_websiteCache.find(m_activeRealm) == m_websiteCache.end() &&
        m_dialable.find(m_activeRealm) == m_dialable.end())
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
    const std::string_view expected = SeasonKeyForRealm(m_activeRealm);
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
                                             const SeasonsDiscoveryResult* optionalDiscovery,
                                             bool websiteUnreachable)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (refreshOrder != m_refreshOrder || expectedGeneration != m_generation)
    {
        return;
    }
    m_websiteCache.erase(targetRealm);
    if (optionalDiscovery != nullptr)
    {
        m_discovery = *optionalDiscovery;
    }
    if (websiteUnreachable && m_classicDirectMode && !m_discovery.ok && optionalDiscovery == nullptr)
    {
        // Website could not be reached before any discovery succeeded: keep direct ConnectServer login & reconnect open.
        m_dialable.erase(targetRealm);
        return;
    }
    m_dialable[targetRealm] = false;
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
            m_realmFromGameConnection = false;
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

bool RealmSessionCache::ApplyRealmFromGameConnection(RealmKey realm)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    const bool changed = (m_activeRealm != realm);
    m_activeRealm = realm;
    m_realmFromGameConnection = true;
    if (!m_discovery.ok)
    {
        // No website discovery governs this session: keep direct connect enabled for whichever realm F5 59 reports.
        m_classicDirectMode = true;
        m_dialable.erase(realm);
    }
    return changed;
}

bool RealmSessionCache::IsRealmFromGameConnection() const
{
    std::lock_guard<std::mutex> lock(m_mutex);
    return m_realmFromGameConnection;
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
        m_realmFromGameConnection = false;
        m_activeRealm = RealmKey::SeasonSix;
        m_activeConnectPort = 44406;
        m_pendingServerId = -1;
        m_pendingGeneration = 0;
    }
    SeasonNineClientState::Instance().Reset();
}

std::optional<std::string> FetchHostNameFromLauncherInfoWithFetcher(const MetadataEndpoint& endpoint,
                                                                    const HttpGetFn& fetcher)
{
    if (!endpoint.ok || !fetcher)
    {
        return std::nullopt;
    }
    const HttpFetchResult resp = fetcher(endpoint.BaseUrl() + "/api/website/launcher-info", 500);
    if (!resp.ok)
    {
        return std::nullopt;
    }
    return Core::Platform::ParseLauncherInfoHostName(resp.body);
}

} // namespace GameLogic::SeasonNine
