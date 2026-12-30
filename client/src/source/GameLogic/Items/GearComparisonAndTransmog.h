// <copyright file="GearComparisonAndTransmog.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <array>
#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace GameLogic::Items
{
enum class EquipmentSlot : std::uint8_t
{
    Helm,
    Armor,
    Pants,
    Gloves,
    Boots,
    WeaponMain,
    WeaponOff,
    Wings,
    Cape,
    Pendant,
    RingLeft,
    RingRight,
};

enum class TransmogSlot : std::uint8_t
{
    Helm,
    Armor,
    Pants,
    Gloves,
    Boots,
    WeaponMain,
    WeaponOff,
    Wings,
    Cape,
};

inline constexpr std::size_t kTransmogSlotCount = 9;
inline constexpr std::size_t kComparedAttributeCount = 14;

enum class AutoClassCode : std::uint8_t
{
    DW,
    DK,
    ELF,
    MG,
    DL,
    SUM,
    RF,
};

enum class ComparisonDirection : std::uint8_t
{
    Upgrade,
    Downgrade,
    Sidegrade,
    EmptySlot,
};

enum class TransmogUnlockMode : std::uint8_t
{
    OwnedItemPattern,
    WardrobeCatalog,
    CosmeticGrant,
};

enum class PvpVisibilityPolicy : std::uint8_t
{
    ShowTransmog,
    ShowRealGearInCompetitivePvp,
    ShowRealGearInCastleSiege,
    ShowRealGearInCrossHostArena,
    ShowRealGearInAllPvp,
};

enum class PvpVisibilityOverride : std::uint8_t
{
    ShowTransmog,
    ShowRealGear,
};

enum class CombatVenueContext : std::uint8_t
{
    TownOrPve,
    Duel1v1,
    FreePk,
    CastleSiege,
    CrossHostArena,
};

enum class DropEventType : std::uint8_t
{
    BloodCastle,
    DevilSquare,
    ChaosCastle,
    WorldBoss,
    Invasion,
    CastleSiege,
    Quest,
    Other,
};

enum class DropSourceType : std::uint8_t
{
    Monster,
    Map,
    Event,
    Box,
};

struct UxLocalizedText
{
    std::string en;
    std::string vi;
};

struct ItemStatsSnapshot
{
    EquipmentSlot slot = EquipmentSlot::WeaponMain;
    bool twoHanded = false;
    int defense = 0;
    int damageMin = 0;
    int damageMax = 0;
    int attackSpeed = 0;
    int excellentOptionsCount = 0;
    int ancientBonus = 0;
    int socketCount = 0;
    int durability = 0;
    int requiredLevel = 0;
    int requiredStrength = 0;
    int requiredAgility = 0;
    int requiredVitality = 0;
    int requiredEnergy = 0;
    int requiredCommand = 0;
};

struct HeroStatRequirementsProfile
{
    int level = 1;
    int strength = 15;
    int agility = 15;
    int vitality = 15;
    int energy = 15;
    int command = 0;
};

struct ComparedAttributesFlags
{
    bool defense = true;
    bool damageMin = true;
    bool damageMax = true;
    bool attackSpeed = true;
    bool excellentOptionsCount = true;
    bool ancientBonus = true;
    bool socketCount = true;
    bool durability = true;
    bool requiredLevel = true;
    bool requiredStrength = true;
    bool requiredAgility = true;
    bool requiredVitality = true;
    bool requiredEnergy = true;
    bool requiredCommand = true;
};

struct GearStatDeltaValues
{
    int defense = 0;
    int damageMin = 0;
    int damageMax = 0;
    int attackSpeed = 0;
    int excellentOptionsCount = 0;
    int ancientBonus = 0;
    int socketCount = 0;
    int durability = 0;
    int requiredLevel = 0;
    int requiredStrength = 0;
    int requiredAgility = 0;
    int requiredVitality = 0;
    int requiredEnergy = 0;
    int requiredCommand = 0;
};

struct GearRequirementGapWarnings
{
    bool levelUnmet = false;
    bool strengthUnmet = false;
    bool agilityUnmet = false;
    bool vitalityUnmet = false;
    bool energyUnmet = false;
    bool commandUnmet = false;

    [[nodiscard]] bool AnyUnmet() const
    {
        return levelUnmet || strengthUnmet || agilityUnmet || vitalityUnmet || energyUnmet || commandUnmet;
    }
};

struct GearComparisonConfig
{
    bool enabled = true;
    std::string locale = "en";
    bool showDeltaBadges = true;
    bool swapPreviewForTwoHanded = true;
    bool hideZeroDeltas = false;
    bool showRequirementGapWarning = true;
    ComparedAttributesFlags comparedAttributes;
    bool pureVisualOnly = true;
};

struct ItemComparisonDeltaResult
{
    std::string locale = "en";
    EquipmentSlot hoveredSlot = EquipmentSlot::WeaponMain;
    std::vector<EquipmentSlot> equippedSlotsCompared;
    bool swapPreviewForTwoHandedApplied = false;
    bool showDeltaBadges = true;
    GearStatDeltaValues deltas;
    GearRequirementGapWarnings requirementWarnings;
    ComparisonDirection overallDirection = ComparisonDirection::EmptySlot;
    std::string headerLabel;
    std::string twoHandedSwapBadgeLabel;
    bool pureVisualOnly = true;
};

struct TransmogItemRef
{
    int group = 0;       // 0..15
    int index = 0;       // 0..511
    int levelVisual = 0; // 0..15
    bool excellentVisual = false;
    bool isPost097dSkin = false;
    std::vector<AutoClassCode> compatibleClassCodes;
};

struct TransmogSlotMapping
{
    TransmogSlot equippedSlot = TransmogSlot::Helm;
    TransmogItemRef displayItemRef;
    TransmogUnlockMode unlockMode = TransmogUnlockMode::OwnedItemPattern;
    bool compatibleClassCheck = true;
    bool revertToRealLook = false;
    bool preservesRealStats = true;
    bool mutatesItemSerialization = false;
};

struct TransmogPvpVisibilityOverrides
{
    PvpVisibilityOverride duel1v1 = PvpVisibilityOverride::ShowRealGear;
    PvpVisibilityOverride freePk = PvpVisibilityOverride::ShowTransmog;
    PvpVisibilityOverride castleSiege = PvpVisibilityOverride::ShowRealGear;
    PvpVisibilityOverride crossHostArena = PvpVisibilityOverride::ShowRealGear;
};

struct TransmogWardrobeConfig
{
    bool enabled = false;
    bool preservesRealStats = true;
    bool mutatesItemSerialization = false;
    bool pureVisualOnly = true;
    bool compatibleClassCheck = true;
    bool classicPurityGuard = true;
    bool hostExplicitPost097dSkinOptIn = false;
    TransmogUnlockMode unlockMode = TransmogUnlockMode::OwnedItemPattern;
    bool revertToRealLook = false;
    PvpVisibilityPolicy pvpVisibilityPolicy = PvpVisibilityPolicy::ShowRealGearInCompetitivePvp;
    TransmogPvpVisibilityOverrides pvpVisibilityOverrides;
    std::vector<TransmogSlotMapping> slotMappings;
};

struct TransmogResolution
{
    bool showTransmog = false;
    std::optional<TransmogItemRef> visualItemRef;
    std::string reasonCode;
    bool preservesRealStats = true;
    bool mutatesItemSerialization = false;
};

struct DropGuideClassicBounds
{
    bool enforceClassicBounds = true;
    int minMapId = 0;
    int maxMapId = 16;
    int minBloodCastleLevel = 1;
    int maxBloodCastleLevel = 6;
    int minDevilSquareLevel = 1;
    int maxDevilSquareLevel = 4;
};

struct DropGuideFilters
{
    std::string itemQuery;
    std::optional<int> itemGroup;
    std::optional<int> itemIndex;
    std::string monsterQuery;
    std::optional<int> monsterId;
    std::optional<int> mapId;
    std::optional<DropEventType> eventType;
    std::optional<std::string> boxCode;
    int minExcellentOptions = 0;
    bool includeActiveOnly = true;
};

struct DropGuideEntry
{
    std::string dropId;
    bool isActive = true;
    bool isHidden = false;
    bool isDisabled = false;
    std::string realmScope = "s6";
    DropSourceType sourceType = DropSourceType::Monster;
    std::string sourceLabelEn;
    std::string sourceLabelVi;
    int itemGroup = 0;
    int itemIndex = 0;
    std::string itemNameEn;
    std::string itemNameVi;
    int minItemLevel = 0;
    int maxItemLevel = 0;
    int minExcellentOptions = 0;
    std::optional<int> mapId;
    std::optional<int> monsterId;
    std::optional<DropEventType> eventType;
    std::optional<int> eventLevel;
    std::optional<std::string> boxCode;
    bool showExactRate = true;
    std::optional<int> dropRateBasisPoints;
};

struct DropGuideConfig
{
    bool enabled = true;
    std::string dataSourceMode = "live-server-config";
    bool forbidStaticWikiTables = true;
    bool requireIsActiveTrue = true;
    bool excludeHiddenAndDisabledItems = true;
    std::string realmScope = "s6";
    std::int64_t configRevision = 0;
    int cacheTtlSeconds = 60;
    bool showExactRates = true;
    DropGuideFilters filters;
    DropGuideClassicBounds classicPureBounds;
};

struct UxValidationResult
{
    bool valid = false;
    std::string reasonCode;
    std::string errorEn;
    std::string errorVi;
};

/// Validates EN/VI plain text with zero GitHub/GitLab links, HTML tags, or ASCII control chars.
[[nodiscard]] bool IsSafeNoGitHubText(std::string_view text);
[[nodiscard]] bool IsSafeFilterQuery(std::string_view text);

[[nodiscard]] UxLocalizedText GetTooltipCompareHeaderCopy();
[[nodiscard]] UxLocalizedText GetTooltipTwoHandedSwapBadgeCopy();
[[nodiscard]] UxLocalizedText GetDropGuideTitleCopy();
[[nodiscard]] UxLocalizedText GetDropGuideLiveNoticeCopy();
[[nodiscard]] UxLocalizedText GetDropGuideEmptyCopy();
[[nodiscard]] UxLocalizedText GetTransmogTitleCopy();
[[nodiscard]] UxLocalizedText GetTransmogPreservesStatsNoticeCopy();
[[nodiscard]] UxLocalizedText GetTransmogRevertButtonCopy();
[[nodiscard]] UxLocalizedText GetTransmogPvpRealGearNoticeCopy();

/// Smart +/- 14-stat gear comparison calculator (includes 2H swap vs main+offhand preview).
[[nodiscard]] ItemComparisonDeltaResult ComputeGearComparisonDelta(
    const GearComparisonConfig& config,
    const ItemStatsSnapshot& hoveredItem,
    const std::optional<ItemStatsSnapshot>& equippedPrimary,
    const std::optional<ItemStatsSnapshot>& equippedSecondary = std::nullopt,
    const std::optional<HeroStatRequirementsProfile>& heroStats = std::nullopt);

/// Validates & parses GearComparisonConfig + TransmogWardrobeConfig + DropGuideConfig contracts.
[[nodiscard]] UxValidationResult ValidateGearComparisonConfig(const GearComparisonConfig& config);
[[nodiscard]] UxValidationResult ValidateTransmogWardrobeConfig(const TransmogWardrobeConfig& config,
                                                                std::string_view realmKey);
[[nodiscard]] UxValidationResult ValidateDropGuideConfig(const DropGuideConfig& config, std::string_view realmKey);

/// Checks class compatibility, Classic 0.97d purity, unlock ownership, and PvP override for a transmog slot.
[[nodiscard]] TransmogResolution ResolveTransmogSlotAppearance(const TransmogWardrobeConfig& config,
                                                                 std::string_view realmKey,
                                                                 AutoClassCode heroClass,
                                                                 TransmogSlot slot,
                                                                 bool lookUnlockedForMode,
                                                                 CombatVenueContext venueContext);

/// Enforces Drop Guide live-only filtering (IsActive, not hidden/disabled) and Classic 0.97d bounds (0..16, BC 1-6, DS 1-4).
[[nodiscard]] std::vector<DropGuideEntry> QueryLiveDropGuideEntries(const DropGuideConfig& config,
                                                                    const std::vector<DropGuideEntry>& liveServerRows,
                                                                    bool* classicBoundsRejected = nullptr);
} // namespace GameLogic::Items
