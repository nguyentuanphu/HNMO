#include "stdafx.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "GameLogic/SeasonNine/PentagramTexts.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include "Character/CharacterManager.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "Network/Server/WSclient.h"
#include "Render/Effects/ZzzEffect.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Hnmo/HnmoInspectBridge.h"
#include "UI/QoL/EquipmentInspectWindow.h"
#include "UI/QoL/EventsTimetableWindow.h"

#include "json.hpp"

#include <algorithm>
#include <cstring>

namespace GameLogic::SeasonNine
{
namespace
{
using nlohmann::json;

std::string ExtractJsonPayload(const BYTE* data, int32_t size)
{
    if (data == nullptr || size <= 5)
    {
        return {};
    }

    const char* start = reinterpret_cast<const char*>(data + 5);
    const size_t maxLen = static_cast<size_t>(size - 5);
    const void* nul = std::memchr(start, '\0', maxLen);
    const size_t len = nul != nullptr ? static_cast<const char*>(nul) - start : maxLen;
    return std::string(start, len);
}

ErrtelEntry ParseErrtel(const json& obj)
{
    ErrtelEntry entry;
    entry.number = obj.value("number", 0);
    entry.element = obj.value("element", 0);
    if (obj.contains("options") && obj["options"].is_array())
    {
        for (const auto& o : obj["options"])
        {
            ErrtelOptionEntry opt;
            opt.index = o.value("index", 0);
            opt.level = o.value("level", 0);
            opt.value = o.value("value", 0);
            opt.name = o.value("name", std::string{});
            entry.options.push_back(std::move(opt));
        }
    }
    return entry;
}

void ReadTerms(const json& from, PentagramTerms& terms)
{
    terms.zen = from.value("zen", std::int64_t{0});
    terms.successRate = from.value("successRate", 0);
    terms.terms = from.value("terms", std::uint32_t{0});
}

std::vector<PentagramMaterial> ReadMaterials(const json& from)
{
    std::vector<PentagramMaterial> materials;
    if (!from.contains("materials") || !from["materials"].is_array())
        return materials;
    for (const auto& entry : from["materials"])
    {
        materials.push_back({entry.value("group", 0), entry.value("number", 0), entry.value("name", std::string{}),
                             entry.value("need", 0), entry.value("have", 0)});
    }
    return materials;
}

std::optional<PentagramUpgrade> ReadUpgrade(const json& item, const char* name, const char* target)
{
    if (!item.contains(name) || !item[name].is_object())
        return std::nullopt;
    const auto& from = item[name];
    PentagramUpgrade upgrade;
    ReadTerms(from, upgrade);
    upgrade.to = from.value(target, 0);
    upgrade.partnerSlot = from.value("partnerSlot", 0);
    upgrade.materials = ReadMaterials(from);
    return upgrade;
}

PentagramMixEntry ReadMix(const json& from)
{
    PentagramMixEntry mix;
    ReadTerms(from, mix);
    mix.mix = from.value("mix", 0);
    mix.slot = from.value("slot", 0);
    mix.materials = ReadMaterials(from);
    if (from.contains("results") && from["results"].is_array())
    {
        for (const auto& result : from["results"])
            mix.results.push_back({result.value("name", std::string{}), result.value("share", 0)});
    }
    if (from.contains("pentagram") && from["pentagram"].is_object())
    {
        const auto& pentagram = from["pentagram"];
        mix.usesPentagram = true;
        mix.pentagramName = pentagram.value("name", std::string{});
        mix.pentagramElement = pentagram.value("element", 0);
        mix.hasErrtels = pentagram.value("hasErrtels", false);
    }
    return mix;
}

void ReadSetAndExtraction(const json& worn, PentagramWornEntry& entry)
{
    if (worn.contains("extract") && worn["extract"].is_array())
    {
        for (const auto& from : worn["extract"])
        {
            const int slot = from.value("slot", -1);
            if (slot < 0 || slot >= static_cast<int>(entry.errtels.size()))
                continue;
            entry.extract.resize(entry.errtels.size());
            ReadTerms(from, entry.extract[slot].emplace());
        }
    }
    if (worn.contains("set") && worn["set"].is_array())
    {
        for (const auto& from : worn["set"])
        {
            PentagramSetOption option;
            option.option = from.value("option", 0);
            option.active = from.value("active", false);
            if (from.contains("needs") && from["needs"].is_array())
            {
                for (const auto& need : from["needs"])
                    option.needs.push_back({need.value("number", 0), need.value("rank", 0), need.value("level", 0)});
            }
            entry.set.push_back(std::move(option));
        }
    }
}
} // namespace

SeasonNineClientState& SeasonNineClientState::Instance()
{
    static SeasonNineClientState instance;
    return instance;
}

void SeasonNineClientState::Reset()
{
    m_requested = false;
    m_featuresRequested = false;
    m_hasServerFeatures = false;
    m_isSeasonNineRealm = false;
    m_isClassicRealm = false;
    m_minimapMarkers = true;
    m_cashShopEnabled = true;
    m_paymentsEnabled = false;
    m_muHelperEnabled = true;
    m_masterLevelEnabled = true;
    m_sdShieldEnabled = true;
    m_gensEnabled = true;
    m_socketsEnabled = true;
    m_eventsTableRemindersEnabled = false;
    m_inspectEquipmentEnabled = false;
    m_windowsOff.clear();
    m_muun = {};
    m_pentagram = {};
    m_muHelperPolicy = {};
    UI::QoL::GlobalEventsTimetableWindow().SetFeatureEnabled(false);
    UI::QoL::GlobalEquipmentInspectWindow().SetFeatureEnabled(false);
}

bool SeasonNineClientState::IsClassicRealm() const
{
    return m_hasServerFeatures
        ? m_isClassicRealm
        : (RealmSessionCache::Instance().ActiveRealm() == RealmKey::Classic);
}

bool SeasonNineClientState::CashShopEnabled() const
{
    return m_hasServerFeatures ? m_cashShopEnabled : !IsClassicRealm();
}

bool SeasonNineClientState::PaymentsEnabled() const
{
    return m_hasServerFeatures && m_paymentsEnabled;
}

bool SeasonNineClientState::MuHelperEnabled() const
{
    return m_hasServerFeatures ? m_muHelperEnabled : !IsClassicRealm();
}

bool SeasonNineClientState::MasterLevelEnabled() const
{
    return m_hasServerFeatures ? m_masterLevelEnabled : !IsClassicRealm();
}

bool SeasonNineClientState::SdShieldEnabled() const
{
    return m_hasServerFeatures ? m_sdShieldEnabled : !IsClassicRealm();
}

bool SeasonNineClientState::GensEnabled() const
{
    return m_hasServerFeatures ? m_gensEnabled : !IsClassicRealm();
}

bool SeasonNineClientState::SocketsEnabled() const
{
    return m_hasServerFeatures ? m_socketsEnabled : !IsClassicRealm();
}

bool SeasonNineClientState::EventsTableRemindersEnabled() const
{
    return m_hasServerFeatures && m_eventsTableRemindersEnabled;
}

bool SeasonNineClientState::InspectEquipmentEnabled() const
{
    return m_hasServerFeatures && m_inspectEquipmentEnabled;
}

bool SeasonNineClientState::HnmoWindowOff(std::string_view name) const
{
    return std::find(m_windowsOff.begin(), m_windowsOff.end(), name) != m_windowsOff.end();
}

void SeasonNineClientState::RequestAllOnce()
{
    mu::ui::hnmo::HnmoInspectBridge::Install();
    if (m_requested || SocketClient == nullptr)
    {
        return;
    }

    m_requested = true;
    RequestFeaturesOnce();
    if (!IsClassicRealm())
    {
        SocketClient->ToGameServer()->SendHnmoMuunCommand(1, 0);
        SocketClient->ToGameServer()->SendHnmoPentagramCommand(1, 0, 0, 0);
    }
}

void SeasonNineClientState::RequestRealmIdentity()
{
    if (SocketClient == nullptr)
        return;

    mu::log::Get("data")->info("[F5-58] Requesting realm identity after login (before character list)");
    SocketClient->ToGameServer()->SendHnmoSeasonNineClientRequest();
}

void SeasonNineClientState::RequestFeatures()
{
    if (SocketClient == nullptr)
        return;

    m_featuresRequested = true;
    SocketClient->ToGameServer()->SendHnmoSeasonNineClientRequest();
}

void SeasonNineClientState::RequestFeaturesOnce()
{
    if (!m_featuresRequested)
        RequestFeatures();
}

bool SeasonNineClientState::HandlePacket(const BYTE* data, int32_t size)
{
    if (data == nullptr || size < 4)
    {
        return false;
    }

    if (data[0] == 0xC1 && size >= 5 && data[2] == 0xF5 && data[3] == 0x5D)
    {
        HandleElementalHit(data, size);
        return true;
    }

    if (data[0] == 0xC2 && size >= 5 && data[3] == 0xF5)
    {
        const BYTE subcode = data[4];
        if (subcode == 0x59)
        {
            HandleClientSettingsJson(ExtractJsonPayload(data, size));
            return true;
        }
        if (subcode == 0x2C)
        {
            HandleMuunJson(ExtractJsonPayload(data, size));
            return true;
        }
        if (subcode == 0x5C)
        {
            HandlePentagramJson(ExtractJsonPayload(data, size));
            return true;
        }
    }

    return false;
}

bool SeasonNineClientState::IsSeasonNineOnlyWorld(int worldIndex)
{
    return worldIndex == 83 || worldIndex == 91 || worldIndex == 92 || (worldIndex >= 94 && worldIndex <= 103);
}

void SeasonNineClientState::HandleClientSettingsJson(const std::string& jsonText)
{
    const json parsed = json::parse(jsonText, nullptr, false);
    if (!parsed.is_object())
    {
        return;
    }

    const std::string season = parsed.value("season", std::string{});
    const std::string realmStr = parsed.value("realm", std::string{});
    const bool isArenaFlag = parsed.value("isArena", false);
    const std::string effectiveRealmKey = !realmStr.empty() ? realmStr : (isArenaFlag ? "arena" : season);

    std::optional<RealmKey> parsedRealm;
    if (effectiveRealmKey == "s9")
    {
        parsedRealm = RealmKey::SeasonNine;
    }
    else if (effectiveRealmKey == "classic")
    {
        parsedRealm = RealmKey::Classic;
    }
    else if (effectiveRealmKey == "arena")
    {
        parsedRealm = RealmKey::Arena;
    }
    else if (effectiveRealmKey == "s6")
    {
        parsedRealm = RealmKey::SeasonSix;
    }
    if (parsedRealm.has_value())
    {
        const bool realmChanged = RealmSessionCache::Instance().ApplyRealmFromGameConnection(*parsedRealm);
        mu::log::Get("data")->info("[F5-59] Game connection announced realm='{}' (changed={})",
                                   effectiveRealmKey, realmChanged);
    }

    const bool hasFeatureFlags =
        parsed.contains("minimap") || parsed.contains("cashShop") || parsed.contains("muHelper") ||
        parsed.contains("windowsOff") || parsed.contains("payments") ||
        parsed.contains("eventsTableReminders") || parsed.contains("inspectEquipment");

    m_isClassicRealm = parsed.value("isClassic", effectiveRealmKey == "classic");
    m_isSeasonNineRealm = effectiveRealmKey.empty() ? !m_isClassicRealm : (effectiveRealmKey == "s9");
    if (!hasFeatureFlags)
    {
        return;
    }

    m_hasServerFeatures = true;
    m_minimapMarkers = parsed.value("minimap", !m_isClassicRealm);
    m_cashShopEnabled = parsed.value("cashShop", !m_isClassicRealm);
    m_paymentsEnabled = parsed.value("payments", false);
    m_muHelperEnabled = parsed.value("muHelper", !m_isClassicRealm);
    m_masterLevelEnabled = parsed.value("masterLevel", !m_isClassicRealm);
    m_sdShieldEnabled = parsed.value("sdShield", !m_isClassicRealm);
    m_gensEnabled = parsed.value("gens", !m_isClassicRealm);
    m_socketsEnabled = parsed.value("sockets", !m_isClassicRealm);
    m_eventsTableRemindersEnabled = parsed.value("eventsTableReminders", false);
    m_inspectEquipmentEnabled = parsed.value("inspectEquipment", false);
    UI::QoL::GlobalEventsTimetableWindow().SetFeatureEnabled(m_eventsTableRemindersEnabled);
    UI::QoL::GlobalEquipmentInspectWindow().SetFeatureEnabled(m_inspectEquipmentEnabled);
    m_windowsOff.clear();
    if (parsed.contains("windowsOff") && parsed["windowsOff"].is_array())
    {
        for (const auto& name : parsed["windowsOff"])
            if (name.is_string())
                m_windowsOff.push_back(name.get<std::string>());
    }
    m_muHelperPolicy = {};
    if (parsed.contains("muHelperPolicy") && parsed["muHelperPolicy"].is_object())
    {
        const auto& mp = parsed["muHelperPolicy"];
        m_muHelperPolicy.enabled = mp.value("enabled", true);
        m_muHelperPolicy.vipLevel = mp.value("vipLevel", 0);
        if (mp.contains("features") && mp["features"].is_object())
        {
            const auto& mf = mp["features"];
            auto readFeat = [&](const char* key, MuHelperFeatureAccess& out)
            {
                if (!mf.contains(key) || !mf[key].is_object())
                    return;
                const auto& o = mf[key];
                out.mode = o.value("mode", out.mode);
                out.allowed = o.value("allowed", out.allowed);
                out.vipRequired = o.value("vipRequired", out.vipRequired);
                out.requiredVipLevel = o.value("requiredVipLevel", out.requiredVipLevel);
            };
            readFeat("buffs", m_muHelperPolicy.buffs);
            readFeat("partySupport", m_muHelperPolicy.partySupport);
            readFeat("partyHeal", m_muHelperPolicy.partyHeal);
        }
    }
}

void SeasonNineClientState::HandleMuunJson(const std::string& jsonText)
{
    const json parsed = json::parse(jsonText, nullptr, false);
    if (!parsed.is_object())
    {
        return;
    }

    m_muun.loaded = true;
    m_muun.enabled = parsed.value("enabled", false);
    m_muun.energy = parsed.value("energy", 0);
    m_muun.stones = parsed.value("stones", 0);
    m_muun.converters = parsed.value("converters", 0);
    m_muun.bag.clear();

    if (parsed.contains("active") && parsed["active"].is_object())
    {
        const auto& a = parsed["active"];
        m_muun.hasActive = true;
        m_muun.active.slot = a.value("slot", 0);
        m_muun.active.group = a.value("group", 0);
        m_muun.active.number = a.value("number", 0);
        m_muun.active.name = a.value("name", std::string{});
        m_muun.active.level = a.value("level", 1);
        m_muun.active.maxLevel = a.value("maxLevel", 1);
        m_muun.active.evolved = a.value("evolved", false);
        m_muun.active.bonusEn = a.value("bonusEn", std::string{});
        m_muun.active.bonusVi = a.value("bonusVi", std::string{});
        m_muun.active.bonus = a.value("bonus", 0);
        m_muun.active.applies = a.value("applies", false);
        m_muun.active.conditionEn = a.value("conditionEn", std::string{});
        m_muun.active.conditionVi = a.value("conditionVi", std::string{});
        m_muun.active.canEvolve = a.value("canEvolve", false);
        m_muun.active.levelUpCost = a.value("levelUpCost", 0);
    }
    else
    {
        m_muun.hasActive = false;
        m_muun.active = {};
    }

    if (parsed.contains("bag") && parsed["bag"].is_array())
    {
        for (const auto& item : parsed["bag"])
        {
            MuunBagEntry entry;
            entry.slot = item.value("slot", 0);
            entry.group = item.value("group", 0);
            entry.number = item.value("number", 0);
            entry.name = item.value("name", std::string{});
            entry.level = item.value("level", 1);
            entry.evolved = item.value("evolved", false);
            entry.active = item.value("active", false);
            entry.energy = item.value("energy", 0);
            m_muun.bag.push_back(std::move(entry));
        }
    }

    m_muun.lastMessage.clear();
    if (parsed.contains("event") && parsed["event"].is_object())
    {
        m_muun.lastMessage = parsed["event"].value("textEn", std::string{});
        if (!m_muun.lastMessage.empty() && g_pSystemLogBox != nullptr)
        {
            g_pSystemLogBox->AddText(StringUtils::NarrowToWide(m_muun.lastMessage).c_str(), mu::ui::window::TYPE_SYSTEM_MESSAGE);
        }
    }

    ++m_muun.generation;
}

void SeasonNineClientState::HandlePentagramJson(const std::string& jsonText)
{
    const json parsed = json::parse(jsonText, nullptr, false);
    if (!parsed.is_object())
    {
        return;
    }

    m_pentagram.loaded = true;
    m_pentagram.enabled = parsed.value("enabled", false);
    // 1: the terms are there; 2: they also name materials.
    const int details = parsed.value("details", 0);
    m_pentagram.hasTerms = details == 1 || details == 2;
    m_pentagram.open = parsed.value("open", false);
    m_pentagram.items.clear();
    m_pentagram.mixes.clear();

    if (parsed.contains("worn") && parsed["worn"].is_object())
    {
        const auto& w = parsed["worn"];
        m_pentagram.hasWorn = true;
        m_pentagram.worn = {};
        m_pentagram.worn.number = w.value("number", 0);
        m_pentagram.worn.element = w.value("element", 0);
        m_pentagram.worn.usable = w.value("usable", 5);
        if (w.contains("errtels") && w["errtels"].is_array())
        {
            for (const auto& slotVal : w["errtels"])
            {
                if (slotVal.is_object())
                {
                    m_pentagram.worn.hasErrtel.push_back(true);
                    m_pentagram.worn.errtels.push_back(ParseErrtel(slotVal));
                }
                else
                {
                    m_pentagram.worn.hasErrtel.push_back(false);
                    m_pentagram.worn.errtels.push_back({});
                }
            }
        }
        ReadSetAndExtraction(w, m_pentagram.worn);
    }
    else
    {
        m_pentagram.hasWorn = false;
        m_pentagram.worn = {};
    }

    if (parsed.contains("items") && parsed["items"].is_array())
    {
        for (const auto& item : parsed["items"])
        {
            PentagramBagEntry entry;
            entry.slot = item.value("slot", 0);
            entry.number = item.value("number", 0);
            entry.element = item.value("element", 0);
            if (item.contains("errtel") && item["errtel"].is_object())
            {
                entry.isPentagram = false;
                entry.errtel = ParseErrtel(item["errtel"]);
                entry.levelUp = ReadUpgrade(item, "levelUp", "toLevel");
                entry.rankUp = ReadUpgrade(item, "rankUp", "toRank");
            }
            else
            {
                entry.isPentagram = true;
                entry.usable = item.value("usable", 0);
            }
            m_pentagram.items.push_back(std::move(entry));
        }
    }

    if (parsed.contains("mixes") && parsed["mixes"].is_array())
    {
        for (const auto& mix : parsed["mixes"])
            m_pentagram.mixes.push_back(ReadMix(mix));
    }

    if (parsed.contains("costs") && parsed["costs"].is_object())
    {
        const auto& c = parsed["costs"];
        m_pentagram.mixNpc = c.value("mixNpc", 0);
        m_pentagram.mixNpcName = c.contains("npcName") && c["npcName"].is_string() ? c["npcName"].get<std::string>() : std::string{};
    }

    m_pentagram.result = parsed.contains("result") && parsed["result"].is_string()
        ? parsed["result"].get<std::string>()
        : std::string{};
    m_pentagram.lastMessage = PentagramResultText(m_pentagram.result, GameConfig::GetInstance().IsVietnamese());
    if (!m_pentagram.lastMessage.empty() && g_pSystemLogBox != nullptr)
    {
        g_pSystemLogBox->AddText(StringUtils::NarrowToWide(m_pentagram.lastMessage).c_str(), mu::ui::window::TYPE_SYSTEM_MESSAGE);
    }

    ++m_pentagram.generation;
    // The player talked to the mix NPC: the window opens at its mixes.
    if (m_pentagram.open && m_pentagram.enabled && g_pNewUISystem != nullptr)
        g_pNewUISystem->Show(mu::ui::window::INTERFACE_PENTAGRAM);
}

void SeasonNineClientState::HandleElementalHit(const BYTE* data, int32_t size)
{
    if (size < 11)
    {
        return;
    }

    const int targetId = (static_cast<int>(data[4]) << 8) | data[5];
    const uint32_t damage = static_cast<uint32_t>(data[6])
        | (static_cast<uint32_t>(data[7]) << 8)
        | (static_cast<uint32_t>(data[8]) << 16)
        | (static_cast<uint32_t>(data[9]) << 24);
    const BYTE element = data[10];
    if (damage == 0)
    {
        return;
    }

    const int charIdx = FindCharacterIndex(targetId);
    if (charIdx < 0 || charIdx >= MAX_CHARACTERS_CLIENT)
    {
        return;
    }

    vec3_t color = {1.0f, 0.5f, 0.1f};
    switch (element)
    {
    case 1: // Fire
        Vector(1.0f, 0.35f, 0.15f, color);
        break;
    case 2: // Water
        Vector(0.25f, 0.65f, 1.0f, color);
        break;
    case 3: // Earth
        Vector(0.35f, 0.9f, 0.35f, color);
        break;
    case 4: // Wind
        Vector(0.75f, 0.95f, 0.85f, color);
        break;
    case 5: // Darkness
        Vector(0.78f, 0.4f, 0.95f, color);
        break;
    default:
        break;
    }

    CreatePoint(CharactersClient[charIdx].Object.Position, static_cast<int>(damage), color, 15.f, true, false);
}
} // namespace GameLogic::SeasonNine
