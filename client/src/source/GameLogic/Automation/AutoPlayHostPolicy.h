// <copyright file="AutoPlayHostPolicy.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <array>
#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace GameLogic::Automation
{
enum class AutoPlayTierMode : std::uint8_t
{
    Classic,
    Standard,
    Ultimate,
};

enum class AutoPlayFeatureMode : std::uint8_t
{
    Off = 0,
    Free = 1,
    VipOnly = 2,
    HigherVip = 3,
};

enum class VipTierAllowed : std::uint8_t
{
    All,
    Vip1Plus,
    Vip2Plus,
};

enum class AutoPlayClassCode : std::uint8_t
{
    DW,
    DK,
    ELF,
    MG,
    DL,
    SUM,
    RF,
};

inline constexpr std::size_t kAutoPlayClassCount = 7;

enum class SkillSlotRole : std::uint8_t
{
    Primary,
    Aoe,
    Combo,
    Debuff,
    Proc,
};

enum class SkillSlotCondition : std::uint8_t
{
    Always,
    NearbyHostilesGt1,
    TargetHpGtPct,
    SelfAttacking,
    Timer,
};

enum class LootCategory : std::uint8_t
{
    Zen,
    Jewels,
    Excellent,
    Ancient,
    Socket,
    Quest,
    Event,
    Consumables,
};

inline constexpr std::size_t kSmartLootCategoryCount = 8;

enum class LootAction : std::uint8_t
{
    Pick,
    Ignore,
};

struct LocalizedText
{
    std::string labelEn;
    std::string labelVi;
};

struct AutoPlaySkillSlot
{
    int slotIndex = 0; // 0..3
    SkillSlotRole role = SkillSlotRole::Primary;
    int skillId = 0;         // 0 = auto-select strongest learned affordable skill
    int intervalSeconds = 0; // 0..999
    SkillSlotCondition condition = SkillSlotCondition::Always;
    int conditionValue = 0; // 0..100
};

struct AutoPlayBuffSlot
{
    int slotIndex = 0;               // 0..3
    int skillId = 0;                 // 0..65535
    int refreshRemainingSeconds = 5; // 0..120
    bool castForParty = false;
    int minIntervalSeconds = 10; // 0..999
};

struct AutoPlayClassPreset
{
    AutoPlayClassCode classCode = AutoPlayClassCode::DW;
    std::string displayLabelEn;
    std::string displayLabelVi;
    std::vector<int> mirroredBaseClassNumbers;
    std::vector<std::string> availableOnRealms;
    std::vector<AutoPlaySkillSlot> skillRotationSlots;
    std::vector<AutoPlayBuffSlot> buffRefreshThresholds;
    int healPotionThresholdPercent = 65;  // 0..99
    int manaPotionThresholdPercent = 40;  // 0..99
    int sdPotionThresholdPercent = 0;     // 0..99
    int healSkillThresholdPercent = 0;    // 0..99
    int partyHealThresholdPercent = 0;    // 0..99
    int rangeTiles = 6;                   // 1..8
    bool fallbackBasicAttack = true;
    bool useCombo = false;
    int retreatHpPercent = 30;            // 0..90
};

struct AutoPlayHostLimits
{
    int minLevel = 1;                  // 1..400
    int maxLevel = 400;                // 1..400
    int zenCostPerInterval = 0;        // 0..100000000
    int chargeIntervalMinutes = 5;     // 1..60
    VipTierAllowed vipTierAllowed = VipTierAllowed::All;
    std::vector<std::string> allowedRealms;
    std::vector<int> allowedMapIds;
    std::vector<int> blockedMapIds;
    int maxHuntingRangeTiles = 6; // 1..8
    int maxObtainRangeTiles = 8;  // 1..8
    bool enforceServerSideSanitization = true;
};

struct AutoPlayFeatureAccessMatrix
{
    AutoPlayFeatureMode sparkleGuide = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode extrasTown = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode manaSdPotions = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode jewelDeposit = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode targetPriority = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode patrol = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode survival = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode bossFocus = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode presetsAndStats = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode stopTimer = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode alerts = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode hudBar = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode autoPickSkills = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode partySupport = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode partyHeal = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode autoRepair = AutoPlayFeatureMode::Free;
    AutoPlayFeatureMode selfDefense = AutoPlayFeatureMode::Free;
};

struct OffAttackLimits
{
    bool enabled = false;
    int maxContinuousHours = 6; // 1..24
    int dailyMaxHours = 12;     // 1..24
    std::vector<int> allowedMapIds;
    std::vector<int> blockedMapIds;
    bool disconnectOnBagFullOrDeath = true;
    int requireMinimumFreeBagSlots = 4;       // 0..32
    int maxOfflineAccountsPerAddressHash = 2; // 1..10
};

struct SmartLootCategories
{
    LootAction zen = LootAction::Pick;
    LootAction jewels = LootAction::Pick;
    LootAction excellent = LootAction::Pick;
    LootAction ancient = LootAction::Pick;
    LootAction socket = LootAction::Pick;
    LootAction quest = LootAction::Pick;
    LootAction event = LootAction::Pick;
    LootAction consumables = LootAction::Ignore;
};

struct SmartLootFilterConfig
{
    SmartLootCategories categories;
    int minItemLevel = 0;               // 0..15
    int minExcellentOptions = 1;        // 0..6
    int minFreeSlotsReserve = 4;        // 0..32
    bool neverDropProtectedItems = true;
    int obtainRangeTiles = 6;           // 1..8
    bool prioritizeRareDrops = true;
    bool autoDepositJewels = false;
    std::vector<std::string> customIncludeKeywords;
    std::vector<std::string> customExcludeKeywords;
};

struct AutoPlayHostPolicy
{
    int schemaVersion = 1;
    std::string realmKey = "s6";
    AutoPlayTierMode tierMode = AutoPlayTierMode::Standard;
    bool enabled = false;
    bool classicAutoPlayLockedOff = true;
    bool unifiedSingleWindow = true;
    bool paidLockActive = false;
    bool enforceFeatureGates = false;
    AutoPlayHostLimits hostLimits;
    AutoPlayFeatureAccessMatrix featureAccess;
    std::array<AutoPlayClassPreset, kAutoPlayClassCount> classPresets;
    OffAttackLimits offAttack;
    SmartLootFilterConfig smartLootFilter;
    std::int64_t revision = 0;
    std::optional<std::string> updatedAt;
    std::optional<std::string> updatedBy;
};

struct AutoPlayPolicyValidationResult
{
    bool valid = false;
    std::string reasonCode;
    std::string errorEn;
    std::string errorVi;
};

struct AutoPlayActivationResult
{
    bool allowed = false;
    bool uiVisible = false;
    bool offAttackAllowed = false;
    std::string reasonCode;
    std::string bannerEn;
    std::string bannerVi;
};

struct LootCandidateItem
{
    LootCategory category = LootCategory::Consumables;
    std::string itemName;
    int itemLevel = 0;
    int excellentOptionCount = 0;
    int distanceTiles = 0;
    bool isProtected = false;
    bool isEquipped = false;
    bool isQuestItem = false;
    bool isAncientItem = false;
    bool isSocketedItem = false;
};

struct LootPickupDecision
{
    bool shouldPick = false;
    int priorityScore = 0; // Higher value picked earlier when prioritizeRareDrops == true
    std::string reasonCode;
};

[[nodiscard]] std::optional<AutoPlayTierMode> ParseAutoPlayTierMode(std::string_view text);
[[nodiscard]] std::string_view FormatAutoPlayTierMode(AutoPlayTierMode mode);
[[nodiscard]] std::optional<AutoPlayClassCode> ParseAutoPlayClassCode(std::string_view text);
[[nodiscard]] std::string_view FormatAutoPlayClassCode(AutoPlayClassCode code);
[[nodiscard]] std::optional<LootCategory> ParseLootCategory(std::string_view text);
[[nodiscard]] std::string_view FormatLootCategory(LootCategory category);
[[nodiscard]] LocalizedText GetLootCategoryLabel(LootCategory category);
[[nodiscard]] std::array<AutoPlayClassCode, kAutoPlayClassCount> AllAutoPlayClassCodes();
[[nodiscard]] std::array<LootCategory, kSmartLootCategoryCount> AllLootCategories();

/// Returns canonical default 7-class preset metadata aligned to BOTS-AI-AND-AUTOPLAY-POLICY.md.
[[nodiscard]] AutoPlayClassPreset DefaultClassPreset(AutoPlayClassCode code);
[[nodiscard]] std::array<AutoPlayClassPreset, kAutoPlayClassCount> DefaultClassPresets();
[[nodiscard]] std::optional<AutoPlayClassCode> ClassCodeFromCharacterClassNumber(int classNumber);
[[nodiscard]] bool IsClassAllowedOnRealm(AutoPlayClassCode code, std::string_view realmKey);

/// Builds a canonical host policy for the requested realm and tier (Classic always resolves OFF).
[[nodiscard]] AutoPlayHostPolicy DefaultAutoPlayHostPolicy(std::string_view realmKey = "s6",
                                                             AutoPlayTierMode tierMode = AutoPlayTierMode::Standard,
                                                             bool enabled = false);

/// Validates full contract compliance, including Classic 0.97d LOCKED OFF invariants.
[[nodiscard]] AutoPlayPolicyValidationResult ValidateAutoPlayHostPolicy(const AutoPlayHostPolicy& policy);

/// Parses JSON matching autoplay-host-policy.schema.json; rejects non-v1 or invalid payloads fail-closed.
[[nodiscard]] std::optional<AutoPlayHostPolicy> ParseAutoPlayHostPolicyJson(std::string_view jsonText,
                                                                            AutoPlayPolicyValidationResult* outResult = nullptr);

/// Enforces Classic 0.97d lock regardless of incoming policy state (defense in depth).
[[nodiscard]] AutoPlayHostPolicy EnforceClassicAutoPlayGuard(const AutoPlayHostPolicy& policy);

/// Evaluates whether AutoPlay UI and runtime/Off-Attack activation are permitted on the client.
[[nodiscard]] AutoPlayActivationResult EvaluateAutoPlayClientActivation(const AutoPlayHostPolicy& policy,
                                                                        int currentMapId,
                                                                        int characterLevel,
                                                                        int vipLevel,
                                                                        int freeBagSlots,
                                                                        bool requestOffAttack);

/// Reads or updates one of the 8 canonical Smart Loot Filter categories.
[[nodiscard]] LootAction GetSmartLootCategoryAction(const SmartLootCategories& categories, LootCategory category);
void SetSmartLootCategoryAction(SmartLootCategories& categories, LootCategory category, LootAction action);

/// Evaluates whether a ground item should be picked under the 8-category Smart Loot Filter rules.
[[nodiscard]] LootPickupDecision EvaluateSmartLootPickup(const SmartLootFilterConfig& filter,
                                                         const LootCandidateItem& candidate,
                                                         int freeBagSlots);

/// Enforces `neverDropProtectedItems`: never drop, destroy, or vendor equipped, protected, quest, ancient, or socketed items.
[[nodiscard]] bool CanDisposeItemSafely(const SmartLootFilterConfig& filter,
                                        const LootCandidateItem& item,
                                        std::string* reasonOut = nullptr);
} // namespace GameLogic::Automation
