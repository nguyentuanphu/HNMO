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

        if (parsed.contains("autoReset") && parsed["autoReset"].is_boolean())
            m_settings.autoReset = parsed["autoReset"].get<bool>();
        if (parsed.contains("allowAutoReset") && parsed["allowAutoReset"].is_boolean())
            m_settings.allowAutoReset = parsed["allowAutoReset"].get<bool>();
        if (parsed.contains("afkSummary") && parsed["afkSummary"].is_boolean())
            m_settings.afkSummary = parsed["afkSummary"].get<bool>();
        if (parsed.contains("allowAfkSummary") && parsed["allowAfkSummary"].is_boolean())
            m_settings.allowAfkSummary = parsed["allowAfkSummary"].get<bool>();

        return true;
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
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 30;
            m_settings.manaPotionsToBuy = 15;
            m_settings.autoDepositJewels = true;
            m_settings.targetPriority = TargetPriority::Nearest;
            m_settings.prioritizeRareDrops = true;
            break;
        case UltimatePreset::AfkFarm:
            m_settings.returnWhenBagFull = true;
            m_settings.returnWhenOutOfPotions = true;
            m_settings.potionsToBuy = 30;
            m_settings.sellJunk = true;
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 35;
            m_settings.manaPotionsToBuy = 25;
            m_settings.useSdPotion = true;
            m_settings.sdThreshold = 40;
            m_settings.autoDepositJewels = true;
            m_settings.patrolEnabled = true;
            m_settings.autoReturnAfterDeath = true;
            break;
        case UltimatePreset::BossHunt:
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 40;
            m_settings.useSdPotion = true;
            m_settings.sdThreshold = 55;
            m_settings.targetPriority = TargetPriority::AggroFirst;
            m_settings.prioritizeRareDrops = true;
            m_settings.bossFocus = true;
            m_settings.retreatHpPercent = 20;
            break;
        case UltimatePreset::Custom:
        default:
            break;
        }
    }

    void HnmoAutoPlayState::ResetSettingsToDefaults()
    {
        const bool keepAutoReset = m_settings.autoReset;
        const bool keepAllowAutoReset = m_settings.allowAutoReset;
        const bool keepAfkSummary = m_settings.afkSummary;
        const bool keepAllowAfkSummary = m_settings.allowAfkSummary;
        m_settings = HnmoAutoPlaySettings{};
        m_settings.autoReset = keepAutoReset;
        m_settings.allowAutoReset = keepAllowAutoReset;
        m_settings.afkSummary = keepAfkSummary;
        m_settings.allowAfkSummary = keepAllowAfkSummary;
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
