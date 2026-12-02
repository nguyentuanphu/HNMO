#pragma once

#include <cstdint>
#include <map>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace GameLogic::SeasonNine
{

enum class RealmKey
{
    SeasonSix,
    SeasonNine,
    Arena,
};

enum class RealmState
{
    Loading,
    Active,
    Disabled,
    Unknown,
};

enum class RealmFailureKind
{
    None,
    Timeout,
    Network,
    Http,
    BadJson,
    BadSchema,
    BadPort,
    DuplicatePort,
};

struct RealmObservation
{
    RealmState state = RealmState::Disabled;
    uint16_t port = 0;
    RealmFailureKind reason = RealmFailureKind::None;
    int httpStatus = 0;
};

struct SeasonsDiscoveryResult
{
    bool ok = false;
    RealmFailureKind errorKind = RealmFailureKind::None;
    RealmObservation s6;
    RealmObservation s9;
    RealmObservation arena;

    const RealmObservation& For(RealmKey key) const;
};

struct WebsiteWorldInfo
{
    std::string worldId;
    std::string season;
    std::string seasonBadge;
    std::string nameEn;
    std::string nameVi;
    bool isRunning = false;
    bool isOpen = false;
    double experienceMultiplier = 1.0;
    int totalPlayers = 0;
    int totalCapacity = 0;
    std::vector<int> serverIds;
};

struct WebsiteServerInfo
{
    int id = 0;
    int players = 0;
    int capacity = 0;
    bool isRunning = true;
    double experienceRate = 1.0;
    double masterExperienceRate = 1.0;
    int maximumLevel = 400;
    int maximumMasterLevel = 200;
    int maximumPartySize = 5;
    int maximumCharactersPerAccount = 5;
};

struct WebsiteDataSnapshot
{
    bool ok = false;
    std::string updatedAt;
    std::vector<WebsiteWorldInfo> worlds;
    std::vector<WebsiteServerInfo> servers;
};

struct HttpFetchResult
{
    bool ok = false;
    long httpStatus = 0;
    RealmFailureKind failureKind = RealmFailureKind::None;
    std::string body;
};

/// Parses `/data/seasons.json` using the same rules as `client/web/src/net/realmDiscovery.ts`.
SeasonsDiscoveryResult ParseSeasonsJson(std::string_view jsonText);

/// Parses `/website/data` or `/website/data/s9` metadata snapshots.
WebsiteDataSnapshot ParseWebsiteDataJson(std::string_view jsonText);

/// Fetches a JSON endpoint via libcurl with a bounded timeout.
HttpFetchResult FetchHttpJson(const std::string& url, long timeoutMs = 2500);

/// Builds the base HTTP URL for `/data/seasons.json` and `/website/data*`.
std::string BuildWebBaseUrl(std::string_view host, int webPort);

/// True only when `realm` is in `RealmState::Active` (never dials `Disabled` or `Unknown`).
bool CanDialRealm(const SeasonsDiscoveryResult& discovery, RealmKey realm);

/// Finds the world `season` (`s6`, `s9`, `arena`) owning `serverId`; returns `std::nullopt` if absent or conflicting.
std::optional<std::string> FindWorldSeasonForServerId(const WebsiteDataSnapshot& snapshot, int serverId);

/// Refreshes `/data/seasons.json` and `/website/data*` for `targetRealm` guarded by the current generation.
bool RefreshRealmMetadata(const std::string& host, int webPort, RealmKey targetRealm);

/// Holds the active realm selection, `/data/seasons.json` discovery state, and `/website/data*` caches.
class RealmSessionCache
{
public:
    static RealmSessionCache& Instance();

    RealmKey ActiveRealm() const { return m_activeRealm; }
    uint16_t ActiveConnectPort() const { return m_activeConnectPort; }
    uint64_t Generation() const { return m_generation; }
    bool IsCurrentGeneration(uint64_t generation) const { return m_generation == generation; }

    void SetDiscovery(const SeasonsDiscoveryResult& discovery);
    const SeasonsDiscoveryResult& Discovery() const { return m_discovery; }

    void SetWebsiteData(RealmKey realm, const WebsiteDataSnapshot& snapshot);
    /// Applies fetched website metadata only if `generation` matches the current realm generation.
    bool ApplyWebsiteDataIfCurrent(uint64_t generation, RealmKey realm, const WebsiteDataSnapshot& snapshot);
    std::optional<WebsiteDataSnapshot> GetWebsiteData(RealmKey realm) const;

    /// Switches the active realm/port, increments generation, clears cached metadata, and resets SeasonNineClientState.
    void SwitchRealm(RealmKey realm, uint16_t connectPort);

    /// Clears all cached realm discovery and website metadata and resets SeasonNineClientState.
    void ClearAll();

private:
    RealmSessionCache() = default;

    RealmKey m_activeRealm = RealmKey::SeasonSix;
    uint16_t m_activeConnectPort = 44406;
    uint64_t m_generation = 1;
    SeasonsDiscoveryResult m_discovery;
    std::map<RealmKey, WebsiteDataSnapshot> m_websiteCache;
};

} // namespace GameLogic::SeasonNine
