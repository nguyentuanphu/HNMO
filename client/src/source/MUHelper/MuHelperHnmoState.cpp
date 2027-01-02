#include "stdafx.h"
#include "MUHelper/MuHelperHnmoState.h"

#include "json.hpp"

#include <algorithm>
#include <cstring>

namespace MUHelper
{
    namespace
    {
        using nlohmann::json;

        void ParseFeature(const json& features, const char* key, UltimateFeatureAccess& out)
        {
            if (!features.contains(key) || !features[key].is_object())
                return;
            const auto& obj = features[key];
            out.mode = obj.value("mode", out.mode);
            out.allowed = obj.value("allowed", out.allowed);
            out.vipRequired = obj.value("vipRequired", out.vipRequired);
            out.requiredVipLevel = obj.value("requiredVipLevel", out.requiredVipLevel);
        }
    }

    bool HnmoAutoPlayState::HandlePolicyPacket(const std::uint8_t* data, std::size_t size)
    {
        if (data == nullptr || size <= 5 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x57)
            return false;

        const char* start = reinterpret_cast<const char*>(data + 5);
        const std::size_t maxLen = size - 5;
        const void* nul = std::memchr(start, '\0', maxLen);
        const std::size_t len = nul != nullptr ? static_cast<std::size_t>(static_cast<const char*>(nul) - start) : maxLen;
        if (len == 0)
            return false;

        const json parsed = json::parse(start, start + len, nullptr, false);
        if (parsed.is_discarded() || !parsed.is_object())
            return false;

        UltimateAutoPlayPolicy next;
        next.v = parsed.value("v", 2);
        next.enabled = parsed.value("enabled", true);
        next.isVip = parsed.value("isVip", false);
        next.vipLevel = parsed.value("vipLevel", next.isVip ? 1 : 0);
        if (parsed.contains("features") && parsed["features"].is_object())
        {
            const auto& f = parsed["features"];
            ParseFeature(f, "sparkleGuide", next.sparkleGuide);
            ParseFeature(f, "extrasTown", next.extrasTown);
            ParseFeature(f, "manaSdPotions", next.manaSdPotions);
            ParseFeature(f, "jewelDeposit", next.jewelDeposit);
            ParseFeature(f, "targetPriority", next.targetPriority);
            ParseFeature(f, "patrol", next.patrol);
            ParseFeature(f, "survival", next.survival);
            ParseFeature(f, "bossFocus", next.bossFocus);
            ParseFeature(f, "presetsStats", next.presetsStats);
        }

        m_policy = next;
        return true;
    }

    namespace
    {
        std::vector<std::uint8_t> EncodeF5Packet(std::uint8_t subCode, const nlohmann::json& payload)
        {
            const std::string jsonText = payload.dump();
            const std::size_t totalLen = 5 + jsonText.size();
            std::vector<std::uint8_t> packet(totalLen);
            packet[0] = 0xC2;
            packet[1] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
            packet[2] = static_cast<std::uint8_t>(totalLen & 0xFFu);
            packet[3] = 0xF5;
            packet[4] = subCode;
            std::copy(jsonText.begin(), jsonText.end(), packet.begin() + 5);
            return packet;
        }

        bool ParseAllowedFlag(const nlohmann::json& parsed, const char* primaryKey, const char* altKey, const char* featureKey, bool fallback)
        {
            if (parsed.contains(primaryKey) && parsed[primaryKey].is_boolean())
                return parsed[primaryKey].get<bool>();
            if (parsed.contains(altKey) && parsed[altKey].is_boolean())
                return parsed[altKey].get<bool>();
            if (parsed.contains("features") && parsed["features"].is_object())
            {
                const auto& f = parsed["features"];
                if (f.contains(featureKey) && f[featureKey].is_boolean())
                    return f[featureKey].get<bool>();
            }
            return fallback;
        }
    }

    bool HnmoAutoPlayState::HandlePrefsPacket(const std::uint8_t* data, std::size_t size)
    {
        if (data == nullptr || size <= 5 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x85)
            return false;

        const char* start = reinterpret_cast<const char*>(data + 5);
        const std::size_t maxLen = size - 5;
        const void* nul = std::memchr(start, '\0', maxLen);
        const std::size_t len = nul != nullptr ? static_cast<std::size_t>(static_cast<const char*>(nul) - start) : maxLen;
        if (len == 0)
            return false;

        const json parsed = json::parse(start, start + len, nullptr, false);
        if (parsed.is_discarded() || !parsed.is_object())
            return false;

        const bool ok = parsed.value("ok", true);
        std::string error;
        if (parsed.contains("error") && parsed["error"].is_string())
            error = parsed["error"].get<std::string>();

        const HnmoAutoPlayPrefs& base = ok ? m_prefs : m_confirmedPrefs;
        HnmoAutoPlayPrefs next = base;
        next.allowAutoReset = parsed.contains("allowAutoReset") && parsed["allowAutoReset"].is_boolean()
            ? parsed["allowAutoReset"].get<bool>()
            : false;
        next.allowAfkSummary = parsed.contains("allowAfkSummary") && parsed["allowAfkSummary"].is_boolean()
            ? parsed["allowAfkSummary"].get<bool>()
            : false;
        next.allowAutoMapProgression = ParseAllowedFlag(parsed, "allowAutoMapProgression", "autoMapProgressionAllowed", "autoMapProgression", base.allowAutoMapProgression);
        next.allowAutoJoinEvents = ParseAllowedFlag(parsed, "allowAutoJoinEvents", "autoJoinEventsAllowed", "autoJoinEvents", base.allowAutoJoinEvents);

        auto boolOr = [&](const char* key, bool fallback) {
            return parsed.contains(key) && parsed[key].is_boolean() ? parsed[key].get<bool>() : fallback;
        };
        auto intOr = [&](const char* key, int fallback) {
            return parsed.contains(key) && parsed[key].is_number_integer() ? parsed[key].get<int>() : fallback;
        };

        next.autoReset = boolOr("autoReset", base.autoReset);
        next.autoResetStopAt = std::max(0, intOr("autoResetStopAt", base.autoResetStopAt));
        next.afkSummary = boolOr("afkSummary", base.afkSummary);
        next.autoStatEnabled = boolOr("autoStatEnabled", base.autoStatEnabled);
        next.strPercent = intOr("strPercent", base.strPercent);
        next.agiPercent = intOr("agiPercent", base.agiPercent);
        next.vitPercent = intOr("vitPercent", base.vitPercent);
        next.enePercent = intOr("enePercent", base.enePercent);
        next.cmdPercent = intOr("cmdPercent", base.cmdPercent);
        next.antiPkRetreat = boolOr("antiPkRetreat", base.antiPkRetreat);
        next.autoMapProgression = boolOr("autoMapProgression", base.autoMapProgression);
        next.autoJoinEvents = boolOr("autoJoinEvents", base.autoJoinEvents);

        ServerOfflevelPrefs serverOfflevel = m_serverOfflevelPrefs;
        serverOfflevel.received = true;
        if (parsed.contains("retreatBelowHpPercent") && parsed["retreatBelowHpPercent"].is_number_integer())
            serverOfflevel.retreatBelowHpPercent = std::clamp(parsed["retreatBelowHpPercent"].get<int>(), 0, 95);
        if (parsed.contains("returnAfterDeath") && parsed["returnAfterDeath"].is_boolean())
            serverOfflevel.returnAfterDeath = parsed["returnAfterDeath"].get<bool>();
        if (parsed.contains("townTripForPotionsAndRepair") && parsed["townTripForPotionsAndRepair"].is_boolean())
            serverOfflevel.townTripForPotionsAndRepair = parsed["townTripForPotionsAndRepair"].get<bool>();
        else
            serverOfflevel.townTripForPotionsAndRepair = std::nullopt;
        if (parsed.contains("autoStopMinutes") && parsed["autoStopMinutes"].is_number_integer())
            serverOfflevel.autoStopMinutes = std::clamp(parsed["autoStopMinutes"].get<int>(), 0, 1440);
        if (parsed.contains("jewelsToVault") && parsed["jewelsToVault"].is_boolean())
            serverOfflevel.jewelsToVault = parsed["jewelsToVault"].get<bool>();
        if (parsed.contains("useSdPotion") && parsed["useSdPotion"].is_boolean())
            serverOfflevel.useSdPotion = parsed["useSdPotion"].get<bool>();
        m_serverOfflevelPrefs = serverOfflevel;

        m_confirmedPrefs = next;
        m_prefs = next;
        if (!ok)
        {
            m_prefsSaveErrorCode = error.empty() ? "save_failed" : error;
        }
        else
        {
            m_prefsSaveErrorCode.clear();
        }
        return true;
    }

    std::vector<std::uint8_t> HnmoAutoPlayState::BuildPrefsQueryPacket() const
    {
        return EncodeF5Packet(0x84, json{{"queryOnly", true}});
    }

    std::vector<std::uint8_t> HnmoAutoPlayState::BuildPrefsSavePacket() const
    {
        if (!m_serverOfflevelPrefs.received)
            return {};
        return EncodeF5Packet(0x84, json{
            {"autoReset", m_prefs.autoReset},
            {"autoResetStopAt", m_prefs.autoResetStopAt},
            {"afkSummary", m_prefs.afkSummary},
            {"autoStatEnabled", m_prefs.autoStatEnabled},
            {"strPercent", m_prefs.strPercent},
            {"agiPercent", m_prefs.agiPercent},
            {"vitPercent", m_prefs.vitPercent},
            {"enePercent", m_prefs.enePercent},
            {"cmdPercent", m_prefs.cmdPercent},
            {"antiPkRetreat", m_prefs.antiPkRetreat},
            {"autoMapProgression", m_prefs.autoMapProgression},
            {"autoJoinEvents", m_prefs.autoJoinEvents},
            {"retreatBelowHpPercent", std::clamp(m_settings.retreatHpPercent, 0, 95)},
            {"returnAfterDeath", m_settings.autoReturnAfterDeath},
            {"townTripForPotionsAndRepair", m_settings.returnWhenOutOfPotions || m_settings.returnWhenBagFull || m_settings.sellJunk},
            {"autoStopMinutes", std::clamp(m_settings.stopAfterMinutes, 0, 1440)},
            {"jewelsToVault", m_settings.autoDepositJewels},
            {"useSdPotion", m_settings.useSdPotion},
        });
    }

    bool HnmoAutoPlayState::ToggleAutoReset(bool enabled)
    {
        if (!m_prefs.allowAutoReset)
            return false;
        m_prefs.autoReset = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::SetAutoResetStopAt(int limit)
    {
        if (!m_prefs.allowAutoReset)
            return false;
        m_prefs.autoResetStopAt = std::max(0, limit);
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::SetStatSplit(int str, int agi, int vit, int ene, int cmd)
    {
        if (str < 0 || agi < 0 || vit < 0 || ene < 0 || cmd < 0)
            return false;
        if (str + agi + vit + ene + cmd != 100)
            return false;
        m_prefs.strPercent = str;
        m_prefs.agiPercent = agi;
        m_prefs.vitPercent = vit;
        m_prefs.enePercent = ene;
        m_prefs.cmdPercent = cmd;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAfkSummary(bool enabled)
    {
        if (!m_prefs.allowAfkSummary)
            return false;
        m_prefs.afkSummary = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAutoStat(bool enabled)
    {
        m_prefs.autoStatEnabled = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAntiPkRetreat(bool enabled)
    {
        m_prefs.antiPkRetreat = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAutoMapProgression(bool enabled)
    {
        if (!m_prefs.allowAutoMapProgression)
            return false;
        m_prefs.autoMapProgression = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAutoJoinEvents(bool enabled)
    {
        if (!m_prefs.allowAutoJoinEvents)
            return false;
        m_prefs.autoJoinEvents = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    void HnmoAutoPlayState::ResetPrefs()
    {
        m_prefs = HnmoAutoPlayPrefs{};
        m_confirmedPrefs = HnmoAutoPlayPrefs{};
        m_serverOfflevelPrefs = ServerOfflevelPrefs{};
        m_settings = HnmoAutoPlaySettings{};
        m_prefsSaveErrorCode.clear();
    }

    void HnmoAutoPlayState::ApplyPreset(UltimatePreset preset)
    {
        m_settings.preset = preset;
        switch (preset)
        {
        case UltimatePreset::Balanced:
            m_settings.returnWhenBagFull = true;
            m_settings.returnWhenOutOfPotions = true;
            m_settings.potionsToBuy = 20;
            m_settings.sellJunk = true;
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 30;
            m_settings.manaPotionsToBuy = 10;
            m_settings.useSdPotion = false;
            m_settings.sdThreshold = 0;
            m_settings.autoDepositJewels = true;
            m_settings.targetPriority = TargetPriority::Nearest;
            m_settings.prioritizeRareDrops = true;
            m_settings.patrolEnabled = false;
            m_settings.patrolIdleSeconds = 0;
            m_settings.retreatHpPercent = 15;
            m_settings.autoReturnAfterDeath = false;
            m_settings.sparkleGuide = false;
            m_settings.bossFocus = false;
            break;
        case UltimatePreset::AfkFarm:
            m_settings.returnWhenBagFull = true;
            m_settings.returnWhenOutOfPotions = true;
            m_settings.potionsToBuy = 40;
            m_settings.sellJunk = true;
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 35;
            m_settings.manaPotionsToBuy = 20;
            m_settings.useSdPotion = true;
            m_settings.sdThreshold = 40;
            m_settings.autoDepositJewels = true;
            m_settings.targetPriority = TargetPriority::Nearest;
            m_settings.prioritizeRareDrops = true;
            m_settings.patrolEnabled = true;
            m_settings.patrolIdleSeconds = 15;
            m_settings.retreatHpPercent = 20;
            m_settings.autoReturnAfterDeath = true;
            m_settings.sparkleGuide = false;
            m_settings.bossFocus = false;
            break;
        case UltimatePreset::BossHunt:
            m_settings.returnWhenBagFull = true;
            m_settings.returnWhenOutOfPotions = true;
            m_settings.potionsToBuy = 30;
            m_settings.sellJunk = true;
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 40;
            m_settings.manaPotionsToBuy = 20;
            m_settings.useSdPotion = true;
            m_settings.sdThreshold = 50;
            m_settings.autoDepositJewels = true;
            m_settings.targetPriority = TargetPriority::AggroFirst;
            m_settings.prioritizeRareDrops = true;
            m_settings.patrolEnabled = false;
            m_settings.patrolIdleSeconds = 0;
            m_settings.retreatHpPercent = 15;
            m_settings.autoReturnAfterDeath = false;
            m_settings.sparkleGuide = true;
            m_settings.bossFocus = true;
            break;
        case UltimatePreset::Custom:
        default:
            break;
        }
    }

    void HnmoAutoPlayState::ResetSettingsToDefaults()
    {
        // Server-synced prefs (autoReset, afkSummary, etc.) live in m_prefs and are kept across reset.
        m_settings = HnmoAutoPlaySettings{};
    }

    void HnmoAutoPlayState::ResetStats()
    {
        m_stats = HnmoSessionStats{};
    }

    void HnmoAutoPlayState::AddPatrolSpot(int map, int x, int y)
    {
        if (m_settings.patrolSpots.size() >= 8)
            return;
        m_settings.patrolSpots.push_back(PatrolSpot{map, x, y});
    }

    void HnmoAutoPlayState::ClearPatrolSpots()
    {
        m_settings.patrolSpots.clear();
    }

    void HnmoAutoPlayState::CycleTargetPriority()
    {
        const int next = (static_cast<int>(m_settings.targetPriority) + 1) % 3;
        m_settings.targetPriority = static_cast<TargetPriority>(next);
        m_settings.preset = UltimatePreset::Custom;
    }

    HnmoAutoPlayState& HnmoState()
    {
        static HnmoAutoPlayState instance;
        return instance;
    }
}
