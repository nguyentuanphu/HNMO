#pragma once

#include <atomic>
#include <cstdint>
#include <functional>
#include <map>
#include <memory>
#include <mutex>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

#include "GameLogic/SeasonNine/MetadataEndpoint.h"

namespace GameLogic::SeasonNine
{
enum class RealmKey
{
    SeasonSix,
    SeasonNine,
    Classic,
    Arena,
};

enum class RealmState
{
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
    Redirect,
    BadJson,
    BadSchema,
    BadPort,
    DuplicatePort,
    WrongTarget,
    /// The target realm is not supported by this client: nothing is fetched or dialled.
    Unsupported,
    /// The TLS handshake or the certificate check failed (untrusted, expired, wrong name, TLS older than 1.2).
    Tls,
    /// The response is larger than `kMaxMetadataBodyBytes`.
    TooLarge,
    /// The metadata settings (WebScheme, WebPort, WebCaFile, the host) were refused: nothing was requested.
    BadConfig,
    /// The URL's scheme is not the one the endpoint allows (an https endpoint never sends an http request).
    SchemeRefused,
};

struct RealmObservation
{
    RealmState state = RealmState::Disabled;
    uint16_t port = 0;
    RealmFailureKind reason = RealmFailureKind::None;
    int httpStatus = 0;
    uint16_t chatPort = 0;
};

struct SeasonsDiscoveryResult
{
    bool ok = false;
    RealmFailureKind errorKind = RealmFailureKind::None;
    std::string errorPath;
    RealmObservation s6;
    RealmObservation s9;
    RealmObservation classic;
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
    // Only accounts with VIP may join; an older server that does not say so has none.
    bool vipOnly = false;
    bool pvpEnabled = true;
};

struct WebsiteDataSnapshot
{
    bool ok = false;
    RealmFailureKind errorKind = RealmFailureKind::None;
    std::string errorPath;
    std::string updatedAt;
    std::vector<WebsiteWorldInfo> worlds;
    std::vector<WebsiteServerInfo> servers;
    std::map<int, std::string> serverSeasonIndex;
};

struct HttpFetchResult
{
    bool ok = false;
    long httpStatus = 0;
    RealmFailureKind failureKind = RealmFailureKind::None;
    std::string body;
    /// libcurl's own words for a failed request (CURLOPT_ERRORBUFFER), for the log only.
    std::string detail;
};

using HttpGetFn = std::function<HttpFetchResult(const std::string& url, long timeoutMs)>;

/// Parses `/data/seasons.json` using the bridge/web discovery contract and checks port uniqueness.
/// `effectiveS6Port` (if > 0) checks that active S9/Arena ports do not collide with the configured S6 port.
SeasonsDiscoveryResult ParseSeasonsJson(std::string_view jsonText, uint16_t effectiveS6Port = 0);

/// Parses `/website/data` or `/website/data/s9` metadata snapshots with full cross-level validation.
WebsiteDataSnapshot ParseWebsiteDataJson(std::string_view jsonText);

/// Fetches one metadata document via libcurl under `policy` (see BuildMetadataTransportPolicy): only the policy's
/// protocol, certificate and name checks on, TLS 1.2 or newer, no redirects, bounded time and size. A failure is
/// reported as it is; there is no retry and never a plain-HTTP fallback.
HttpFetchResult FetchMetadataJson(const std::string& url, const MetadataTransportPolicy& policy,
                                  const std::atomic<bool>* cancelFlag = nullptr);

/// The production fetcher for `endpoint`: FetchMetadataJson with the endpoint's policy and the request's timeout.
HttpGetFn MakeMetadataFetcher(const MetadataEndpoint& endpoint);

/// Like MakeMetadataFetcher, aborting early via libcurl progress callback when `*cancelFlag` becomes true.
HttpGetFn MakeCancelableMetadataFetcher(const MetadataEndpoint& endpoint,
                                        std::shared_ptr<const std::atomic<bool>> cancelFlag);

/// Like MakeMetadataFetcher, with a larger body limit for binary host pack assets (.ozg/.ozd).
HttpGetFn MakeAssetFetcher(const MetadataEndpoint& endpoint, std::size_t maxBodyBytes);

/// A short English and Vietnamese line for a failed metadata request, for the server choice and the log.
std::string DescribeMetadataFailure(RealmFailureKind kind);

/// True only when `discovery.ok` and `realm` is in `RealmState::Active` with a valid port (`1..65535`).
bool CanDialRealm(const SeasonsDiscoveryResult& discovery, RealmKey realm);

/// Whether the desktop client can enter `realm`. All four realms (`SeasonSix`, `SeasonNine`, `Classic`, `Arena`)
/// are supported on desktop; `Classic` and `Arena` are advertised only when the host enables them (`RealmState::Active`).
bool IsRealmSupportedOnDesktop(RealmKey realm);

/// The realm tabs of the server choice for a valid discovery: active realms supported on desktop (Season 6.3 and
/// Season 9 are omitted when disabled; Classic and Arena appear only when active). Empty without a valid discovery.
std::vector<RealmKey> RealmTabsToShow(const SeasonsDiscoveryResult& discovery);

/// Returns the preferred active desktop realm (`SeasonSix` when active, otherwise `SeasonNine`, otherwise `Classic`).
std::optional<RealmKey> PreferredDesktopRealm(const SeasonsDiscoveryResult& discovery);

/// The realm whose connect server listens on `connectPort` in a valid discovery (an active realm only), such as
/// Season 9 or Arena for a client started on that realm's connect port without the realm tab; nullopt when no active
/// realm has that port, the realm is not supported on the desktop, or the discovery is not valid.
std::optional<RealmKey> FindRealmOfConnectPort(const SeasonsDiscoveryResult& discovery, uint16_t connectPort);

/// Makes the realm of the connect port the client was started with (by a launcher or client.ini) the active one, or
/// the preferred realm when no active realm has that port. Returns the connect port to dial; `connectPort` unchanged
/// when the discovery is not valid or has no realm for the desktop.
uint16_t ActivateRealmOfConnectPort(const SeasonsDiscoveryResult& discovery, uint16_t connectPort);

/// Finds the world `season` (`s6`, `s9`, `arena`, `classic`) owning `serverId` in a valid snapshot; returns `std::nullopt` otherwise.
std::optional<std::string> FindWorldSeasonForServerId(const WebsiteDataSnapshot& snapshot, int serverId);

/// Canonical season key ("s6", "s9", "arena", "classic") for `realm`.
std::string_view SeasonKeyForRealm(RealmKey realm);

/// Default ChatServer TCP port for `realmKey` (`45980` for `s6`, `46080` for `s9`, `46180` for `arena`, `46280` for `classic`).
uint16_t DefaultChatPortForRealm(std::string_view realmKey);

/// Website metadata endpoint path ("/website/data", "/website/data/s9", "/website/data/arena", "/website/data/classic") for `realm`.
std::string_view WebsiteDataPathForRealm(RealmKey realm);

/// Resolves the host-set world name in `locale` ("vi" prefers `nameVi` then `nameEn`; other locales use `nameEn`).
std::string ResolveWebsiteWorldName(const WebsiteWorldInfo& world, std::string_view locale);

/// Builds ConnectServer groupId -> host-set world name mappings from `snapshot` for `locale`, preferring worlds in
/// `preferredSeason` when specified. Matched worlds with empty names map to empty string so callers use `DefaultServerGroupName`.
std::map<int, std::string> BuildHostWorldGroupNames(const WebsiteDataSnapshot& snapshot,
                                                    std::string_view locale,
                                                    std::string_view preferredSeason = {});

/// Returns true when the website could not be reached (no answer, or tunnel/proxy 502/503/504/52x).
bool IsWebsiteUnreachableFailure(RealmFailureKind kind, int httpStatus = 0);

/// Refreshes `/data/seasons.json` and `/website/data*` for `targetRealm` atomically under a refresh token.
/// A refused `endpoint` requests nothing and fails with `BadConfig`.
bool RefreshRealmMetadata(const MetadataEndpoint& endpoint, RealmKey targetRealm,
                          RealmFailureKind* outErrorKind = nullptr);

/// Testable overload accepting a custom HTTP fetcher and optional `effectiveS6Port`.
bool RefreshRealmMetadataWithFetcher(const MetadataEndpoint& endpoint, RealmKey targetRealm,
                                     const HttpGetFn& fetcher, uint16_t effectiveS6Port = 0,
                                     RealmFailureKind* outErrorKind = nullptr,
                                     std::string* outErrorPath = nullptr);

/// Fetches `/api/website/launcher-info` via `fetcher` and returns the configured host display name, if present.
std::optional<std::string> FetchHostNameFromLauncherInfoWithFetcher(const MetadataEndpoint& endpoint,
                                                                    const HttpGetFn& fetcher);

/// Holds the active realm selection, `/data/seasons.json` discovery state, and `/website/data*` caches.
class RealmSessionCache
{
public:
    static RealmSessionCache& Instance();

    RealmKey ActiveRealm() const;
    uint16_t ActiveConnectPort() const;
    /// Active realm's discovered ChatServer port, or `DefaultChatPortForRealm` when absent (`0`).
    uint16_t ActiveChatPort() const;
    uint64_t Generation() const;
    bool IsCurrentGeneration(uint64_t generation) const;

    void SetClassicDirectMode(bool enabled);
    bool IsClassicDirectMode() const;

    void SetDiscovery(const SeasonsDiscoveryResult& discovery);
    SeasonsDiscoveryResult Discovery() const;

    void SetWebsiteData(RealmKey realm, const WebsiteDataSnapshot& snapshot);
    /// Applies fetched website metadata only if `generation` matches the current realm generation.
    bool ApplyWebsiteDataIfCurrent(uint64_t generation, RealmKey realm, const WebsiteDataSnapshot& snapshot);
    std::optional<WebsiteDataSnapshot> GetWebsiteData(RealmKey realm) const;

    /// Returns true only if `realm` is currently validated and dialable (or classic direct S6 mode applies).
    bool CanDialConnectEndpoint(RealmKey realm) const;

    /// Returns true if `serverId` is valid for the active realm's current validated website snapshot.
    bool CanDialGameServer(int serverId) const;

    /// Records the server choice + generation when requesting a game server address from ConnectServer.
    bool BeginServerConnectRequest(int serverId);

    /// Validates and clears the pending server choice on `ReceiveServerConnect` (false if stale/invalid).
    /// `serverIdOut` (optional) receives the chosen server ID when the choice is valid, else -1.
    bool ConsumeValidPendingServerChoice(int* serverIdOut = nullptr);

    /// Revokes dial permission for `targetRealm` at the start of a refresh and returns a refresh order token.
    uint64_t BeginRefresh(RealmKey targetRealm);

    /// Atomically publishes `discovery` and `snapshot` if the refresh token still matches current state.
    bool CommitRefreshIfCurrent(uint64_t refreshOrder, uint64_t expectedGeneration, RealmKey targetRealm,
                                const SeasonsDiscoveryResult& discovery, const WebsiteDataSnapshot& snapshot);

    /// Marks `targetRealm` non-dialable after a failed refresh if the token is still current.
    /// When `websiteUnreachable` is true in direct mode with no prior discovery, leaves direct dialing open.
    void FailRefreshIfCurrent(uint64_t refreshOrder, uint64_t expectedGeneration, RealmKey targetRealm,
                              const SeasonsDiscoveryResult* optionalDiscovery = nullptr,
                              bool websiteUnreachable = false);

    /// Switches the active realm/port, increments generation, clears cached metadata, and resets SeasonNineClientState.
    void SwitchRealm(RealmKey realm, uint16_t connectPort);

    /// Records the authoritative realm reported by the game connection (F5 59), taking precedence over website metadata.
    /// Returns true if the active realm changed.
    bool ApplyRealmFromGameConnection(RealmKey realm);

    /// Returns true if the active realm was set authoritatively by the game connection for the current generation.
    bool IsRealmFromGameConnection() const;

    /// Clears all cached realm discovery and website metadata and resets SeasonNineClientState.
    void ClearAll();

private:
    RealmSessionCache() = default;

    mutable std::mutex m_mutex;
    RealmKey m_activeRealm = RealmKey::SeasonSix;
    uint16_t m_activeConnectPort = 44406;
    uint64_t m_generation = 1;
    uint64_t m_refreshOrder = 0;
    bool m_classicDirectMode = true;
    bool m_realmFromGameConnection = false;
    SeasonsDiscoveryResult m_discovery;
    std::map<RealmKey, WebsiteDataSnapshot> m_websiteCache;
    std::map<RealmKey, bool> m_dialable;
    int m_pendingServerId = -1;
    uint64_t m_pendingGeneration = 0;
};

} // namespace GameLogic::SeasonNine
