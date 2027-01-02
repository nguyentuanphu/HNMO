#pragma once

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace MUHelper
{
    enum class UltimatePreset : int
    {
        Balanced = 0,
        AfkFarm = 1,
        BossHunt = 2,
        Custom = 3,
    };

    enum class TargetPriority : int
    {
        Nearest = 0,
        AggroFirst = 1,
        LowestHp = 2,
    };

    struct PatrolSpot
    {
        int map = 0;
        int x = 0;
        int y = 0;
    };

    struct UltimateFeatureAccess
    {
        int mode = 0; // 0 = Off, 1 = Free, 2 = VipOnly (Lv 1+), 3 = HigherVip (Lv 2+)
        bool allowed = false;
        bool vipRequired = false;
        int requiredVipLevel = 0;
    };

    struct UltimateAutoPlayPolicy
    {
        int v = 2;
        bool enabled = true;
        bool isVip = false;
        int vipLevel = 0;
        UltimateFeatureAccess sparkleGuide{1, true, false, 0};
        UltimateFeatureAccess extrasTown{2, false, true, 1};
        UltimateFeatureAccess manaSdPotions{3, false, true, 2};
        UltimateFeatureAccess jewelDeposit{3, false, true, 2};
        UltimateFeatureAccess targetPriority{3, false, true, 2};
        UltimateFeatureAccess patrol{3, false, true, 2};
        UltimateFeatureAccess survival{3, false, true, 2};
        UltimateFeatureAccess bossFocus{3, false, true, 2};
        UltimateFeatureAccess presetsStats{3, false, true, 2};
    };

    struct HnmoAutoPlaySettings
    {
        bool returnWhenBagFull = false;
        bool returnWhenOutOfPotions = false;
        int potionsToBuy = 0;
        bool sellJunk = false;
        int stopAfterMinutes = 0;
        bool alertOnDeath = false;
        bool alertOnBagFull = false;

        UltimatePreset preset = UltimatePreset::Custom;
        bool useManaPotion = false;
        int manaThreshold = 0;
        int manaPotionsToBuy = 0;
        bool useSdPotion = false;
        int sdThreshold = 0;
        bool autoDepositJewels = false;
        TargetPriority targetPriority = TargetPriority::Nearest;
        bool prioritizeRareDrops = false;
        bool patrolEnabled = false;
        int patrolIdleSeconds = 0;
        std::vector<PatrolSpot> patrolSpots;
        int retreatHpPercent = 0;
        bool autoReturnAfterDeath = false;
        bool autoReset = false;
        bool allowAutoReset = false;
        bool afkSummary = true;
        bool allowAfkSummary = false;
        bool sparkleGuide = false;
        bool bossFocus = false;
    };

    struct HnmoSessionStats
    {
        uint64_t elapsedMs = 0;
        uint64_t kills = 0;
        uint64_t expGained = 0;
        uint64_t zenGained = 0;
        uint64_t rarePickups = 0;
        uint64_t potionsDrunk = 0;
        uint64_t jewelDeposits = 0;
        uint64_t townTrips = 0;
    };

    class HnmoAutoPlayState
    {
    public:
        const UltimateAutoPlayPolicy& Policy() const { return m_policy; }
        HnmoAutoPlaySettings& Settings() { return m_settings; }
        const HnmoAutoPlaySettings& Settings() const { return m_settings; }
        HnmoSessionStats& Stats() { return m_stats; }
        const HnmoSessionStats& Stats() const { return m_stats; }

        bool HandlePolicyPacket(const std::uint8_t* data, std::size_t size);
        bool HandlePrefsPacket(const std::uint8_t* data, std::size_t size);
        void SetPolicyForTesting(const UltimateAutoPlayPolicy& policy) { m_policy = policy; }
        void ApplyPreset(UltimatePreset preset);
        void ResetSettingsToDefaults();
        void ResetStats();
        void AddPatrolSpot(int map, int x, int y);
        void ClearPatrolSpots();
        void CycleTargetPriority();

        bool OnTrip() const { return m_onTrip; }
        void SetOnTrip(bool onTrip, std::string stepLabel = {})
        {
            m_onTrip = onTrip;
            m_tripStepLabel = std::move(stepLabel);
        }
        const std::string& TripStepLabel() const { return m_tripStepLabel; }

    private:
        UltimateAutoPlayPolicy m_policy;
        HnmoAutoPlaySettings m_settings;
        HnmoSessionStats m_stats;
        bool m_onTrip = false;
        std::string m_tripStepLabel;
    };

    HnmoAutoPlayState& HnmoState();
}
