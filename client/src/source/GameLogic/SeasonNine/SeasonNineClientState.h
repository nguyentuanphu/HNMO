#pragma once

#include "stdafx.h"

#include <cstdint>
#include <optional>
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

// What a mix or an extraction costs and how likely it is. The confirmation sends `terms` back: the server refuses the
// action when anything differs from what the player saw.
struct PentagramTerms
{
    std::int64_t zen = 0;
    int successRate = 0; // out of 10,000
    std::uint32_t terms = 0;
};

// An item which an action takes from the bag: how many it needs and how many the player has.
struct PentagramMaterial
{
    int group = 0;
    int number = 0;
    std::string name;
    int need = 0;
    int have = 0;
};

// The level up or the rank up of an errtel of the bag.
struct PentagramUpgrade : PentagramTerms
{
    int to = 0;          // the level or the rank which a success gives
    int partnerSlot = 0; // the second errtel, used up; only while the materials are off
    std::vector<PentagramMaterial> materials;
};

// One of the mixes at the mix NPC.
struct PentagramMixEntry : PentagramTerms
{
    struct Result
    {
        std::string name;
        int share = 0;
    };
    int mix = 0;
    int slot = 0; // the bag slot of the pentagram which is used up; 0 for a mix without one
    std::vector<PentagramMaterial> materials;
    std::vector<Result> results;
    bool usesPentagram = false;
    std::string pentagramName;
    int pentagramElement = 0;
    bool hasErrtels = false;
};

struct PentagramSetOption
{
    struct Need
    {
        int number = 0;
        int rank = 0;
        int level = 0;
    };
    int option = 0;
    bool active = false;
    std::vector<Need> needs;
};

struct PentagramWornEntry
{
    int number = 0;
    int element = 0;
    int usable = 5;
    std::vector<bool> hasErrtel;
    std::vector<ErrtelEntry> errtels;
    std::vector<std::optional<PentagramTerms>> extract; // by errtel slot
    std::vector<PentagramSetOption> set;
};

struct PentagramBagEntry
{
    int slot = 0;
    int number = 0;
    int element = 0;
    bool isPentagram = false;
    int usable = 0;
    ErrtelEntry errtel;
    std::optional<PentagramUpgrade> levelUp;
    std::optional<PentagramUpgrade> rankUp;
};

struct PentagramStateData
{
    bool loaded = false;
    bool enabled = false;
    bool hasWorn = false;
    PentagramWornEntry worn;
    // Whether the server sends the terms of the mixes and the extraction.
    bool hasTerms = false;
    // Set when the player talked to the mix NPC: the window opens at its mixes.
    bool open = false;
    std::vector<PentagramBagEntry> items;
    std::vector<PentagramMixEntry> mixes;
    int mixNpc = 0;
    std::string mixNpcName;
    std::string result;
    std::string lastMessage;
    uint64_t generation = 0;
};

struct MuHelperFeatureAccess
{
    int mode = 1; // 0 = Off, 1 = Free, 2 = VipOnly, 3 = HigherVip
    bool allowed = true;
    bool vipRequired = false;
    int requiredVipLevel = 0;
};

struct MuHelperPolicyData
{
    bool enabled = true;
    int vipLevel = 0;
    MuHelperFeatureAccess buffs;
    MuHelperFeatureAccess partySupport;
    MuHelperFeatureAccess partyHeal;
};

class SeasonNineClientState
{
public:
    static SeasonNineClientState& Instance();

    void Reset();
    void RequestAllOnce();
    // Asks for the realm identity right after login (before character select) without suppressing the in-world feature request.
    void RequestRealmIdentity();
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
    bool EventsTableRemindersEnabled() const;
    bool InspectEquipmentEnabled() const;
    /// Whether the server says that this HNMO window's feature is switched off (its "windowsOff" list).
    bool HnmoWindowOff(std::string_view name) const;
    bool IsSeasonNineRealm() const { return m_isSeasonNineRealm; }
    bool IsClassicRealm() const;
    const MuunStateData& Muun() const { return m_muun; }
    const PentagramStateData& Pentagram() const { return m_pentagram; }
    const MuHelperPolicyData& MuHelperPolicy() const { return m_muHelperPolicy; }

    static bool IsSeasonNineOnlyWorld(int worldIndex);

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
    bool m_eventsTableRemindersEnabled = false;
    bool m_inspectEquipmentEnabled = false;
    std::vector<std::string> m_windowsOff;
    MuunStateData m_muun;
    PentagramStateData m_pentagram;
    MuHelperPolicyData m_muHelperPolicy;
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
