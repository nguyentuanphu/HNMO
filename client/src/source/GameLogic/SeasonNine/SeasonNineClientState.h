#pragma once

#include "stdafx.h"

#include <cstdint>
#include <string>
#include <vector>

namespace GameLogic::SeasonNine
{
struct MuunActiveEntry
{
    int slot = 0;
    int group = 0;
    int number = 0;
    std::string name;
    int level = 1;
    int maxLevel = 1;
    bool evolved = false;
    std::string bonusEn;
    std::string bonusVi;
    int bonus = 0;
    bool applies = false;
    std::string conditionEn;
    std::string conditionVi;
    bool canEvolve = false;
    int levelUpCost = 0;
};

struct MuunBagEntry
{
    int slot = 0;
    int group = 0;
    int number = 0;
    std::string name;
    int level = 1;
    bool evolved = false;
    bool active = false;
    int energy = 0;
};

struct MuunStateData
{
    bool loaded = false;
    bool enabled = false;
    bool hasActive = false;
    MuunActiveEntry active;
    std::vector<MuunBagEntry> bag;
    int energy = 0;
    int stones = 0;
    int converters = 0;
    std::string lastMessage;
    uint64_t generation = 0;
};

struct ErrtelOptionEntry
{
    int index = 0;
    int level = 0;
    int value = 0;
    std::string name;
};

struct ErrtelEntry
{
    int number = 0;
    int element = 0;
    std::vector<ErrtelOptionEntry> options;
};

struct PentagramWornEntry
{
    int number = 0;
    int element = 0;
    int usable = 5;
    std::vector<bool> hasErrtel;
    std::vector<ErrtelEntry> errtels;
};

struct PentagramBagEntry
{
    int slot = 0;
    int number = 0;
    int element = 0;
    bool isPentagram = false;
    int usable = 0;
    ErrtelEntry errtel;
};

struct PentagramStateData
{
    bool loaded = false;
    bool enabled = false;
    bool hasWorn = false;
    PentagramWornEntry worn;
    std::vector<PentagramBagEntry> items;
    int levelUpZenPerLevel = 100000;
    int rankUpZen = 1000000;
    int extractZen = 100000;
    int mixNpc = 0;
    std::string result;
    std::string lastMessage;
    uint64_t generation = 0;
};

class SeasonNineClientState
{
public:
    static SeasonNineClientState& Instance();

    void Reset();
    void RequestAllOnce();
    // Asks which features the host turned on (the cash shop, payments). Season 6.3, Season 9 and Classic answer; the Arena,
    // which has no cash shop, does not.
    void RequestFeatures();
    // The same, once per character that enters the game.
    void RequestFeaturesOnce();
    bool HandlePacket(const BYTE* data, int32_t size);

    bool MinimapMarkersEnabled() const { return m_minimapMarkers; }
    bool CashShopEnabled() const;
    bool PaymentsEnabled() const;
    bool MuHelperEnabled() const;
    bool MasterLevelEnabled() const;
    bool SdShieldEnabled() const;
    bool GensEnabled() const;
    bool SocketsEnabled() const;
    /// Whether the server says that this HNMO window's feature is switched off (its "windowsOff" list).
    bool HnmoWindowOff(std::string_view name) const;
    bool IsSeasonNineRealm() const { return m_isSeasonNineRealm; }
    bool IsClassicRealm() const;
    const MuunStateData& Muun() const { return m_muun; }
    const PentagramStateData& Pentagram() const { return m_pentagram; }

    static bool IsSeasonNineOnlyWorld(int worldIndex);
    static const char* ElementName(int element);
    static std::string FormatErrtelSummary(const ErrtelEntry& errtel);

private:
    SeasonNineClientState() = default;

    void HandleClientSettingsJson(const std::string& jsonText);
    void HandleMuunJson(const std::string& jsonText);
    void HandlePentagramJson(const std::string& jsonText);
    void HandleElementalHit(const BYTE* data, int32_t size);

    bool m_requested = false;
    bool m_featuresRequested = false;
    bool m_hasServerFeatures = false;
    bool m_isSeasonNineRealm = false;
    bool m_isClassicRealm = false;
    bool m_minimapMarkers = true;
    bool m_cashShopEnabled = true;
    bool m_paymentsEnabled = false;
    bool m_muHelperEnabled = true;
    bool m_masterLevelEnabled = true;
    bool m_sdShieldEnabled = true;
    bool m_gensEnabled = true;
    bool m_socketsEnabled = true;
    std::vector<std::string> m_windowsOff;
    MuunStateData m_muun;
    PentagramStateData m_pentagram;
};

inline SeasonNineClientState& ClientState()
{
    return SeasonNineClientState::Instance();
}

inline bool CanToggleVipHotkey(const SeasonNineClientState& state)
{
    return !state.IsClassicRealm();
}
} // namespace GameLogic::SeasonNine
