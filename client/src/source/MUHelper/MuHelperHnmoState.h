#pragma once

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace MUHelper
{
    enum OfflevelDirtyBit : std::uint8_t
    {
        RetreatHp = 1u << 0,
        ReturnAfterDeath = 1u << 1,
        TownTrip = 1u << 2,
        AutoStopMinutes = 1u << 3,
        JewelsToVault = 1u << 4,
        UseSdPotion = 1u << 5,
    };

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
        bool sparkleGuide = false;
        bool bossFocus = false;
    };

    struct HnmoAutoPlayPrefs
    {
        bool autoStatEnabled = false;
        int strPercent = 0;
        int agiPercent = 0;
        int vitPercent = 0;
        int enePercent = 0;
        int cmdPercent = 0;
        bool antiPkRetreat = false;
        bool autoMapProgression = false;
        bool autoJoinEvents = false;
        bool autoReset = false;
        int autoResetStopAt = 0;
        bool afkSummary = false;
        bool allowAutoReset = false;
        bool allowAfkSummary = false;
        bool allowAutoMapProgression = false;
        bool allowAutoJoinEvents = false;
    };

    struct ServerOfflevelPrefs
    {
        bool received = false;
        int retreatBelowHpPercent = 0;
        bool returnAfterDeath = false;
        std::optional<bool> townTripForPotionsAndRepair;
        int autoStopMinutes = 0;
        bool jewelsToVault = false;
        bool useSdPotion = false;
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
        std::vector<std::uint8_t> BuildPrefsQueryPacket() const;
        std::vector<std::uint8_t> BuildPrefsSavePacket() const;
        bool ToggleAutoReset(bool enabled);
        bool SetAutoResetStopAt(int limit);
        bool SetStatSplit(int str, int agi, int vit, int ene, int cmd);
        bool ToggleAfkSummary(bool enabled);
        bool ToggleAutoStat(bool enabled);
        bool ToggleAntiPkRetreat(bool enabled);
        bool ToggleAutoMapProgression(bool enabled);
        bool ToggleAutoJoinEvents(bool enabled);
        const HnmoAutoPlayPrefs& Prefs() const { return m_prefs; }
        const ServerOfflevelPrefs& ServerOfflevelPrefsState() const { return m_serverOfflevelPrefs; }
        bool PrefsSaveFailed() const { return !m_prefsSaveErrorCode.empty(); }
        const std::string& PrefsSaveErrorCode() const { return m_prefsSaveErrorCode; }
        void ResetPrefs();
        void MarkOfflevelFieldDirty(std::uint8_t bit);
        void SetCharacterIdentity(std::string_view season, std::string_view characterName, std::string_view serverAddress = {});
        const std::string& Season() const { return m_season; }
        const std::string& CharacterName() const { return m_characterName; }
        const std::string& ServerAddress() const { return m_serverAddress; }
        bool NeedsPendingSaveAfterFirstReply() const noexcept { return m_pendingSaveAfterFirstReply; }
        void ClearPendingSaveAfterFirstReply() noexcept { m_pendingSaveAfterFirstReply = false; }
        std::filesystem::path ExtrasFilePath() const;
        std::string SerializeExtrasJson() const;
        bool ApplyExtrasJson(std::string_view jsonText);
        bool SaveExtrasToFile(const std::filesystem::path& path) const;
        bool LoadExtrasFromFile(const std::filesystem::path& path);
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
        HnmoAutoPlayPrefs m_prefs;
        HnmoAutoPlayPrefs m_confirmedPrefs;
        ServerOfflevelPrefs m_serverOfflevelPrefs;
        HnmoSessionStats m_stats;
        bool m_onTrip = false;
        bool m_pendingSaveAfterFirstReply = false;
        std::uint8_t m_offlevelDirtyMask = 0;
        std::string m_season;
        std::string m_characterName;
        std::string m_serverAddress;
        std::string m_tripStepLabel;
        std::string m_prefsSaveErrorCode;
    };

    HnmoAutoPlayState& HnmoState();
}
