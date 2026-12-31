// <copyright file="MultiSeasonClassAndSlotGuard.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstdint>

namespace GameLogic::SeasonNine
{
/// Shipped and supported Tier 1 season profiles for the unified Desktop C++ client.
enum class SeasonProfile : std::uint8_t
{
    Classic097d = 0,
    SeasonSixThree = 1,
    SeasonNine = 2,
    Arena = 3,
};

/// Base playable character classes (0..6, matching MU Online Class & 0x07).
enum class BaseCharacterClass : std::uint8_t
{
    DarkWizard = 0,
    DarkKnight = 1,
    FairyElf = 2,
    MagicGladiator = 3,
    DarkLord = 4,
    Summoner = 5,
    RageFighter = 6,
};

inline constexpr int kMaxStandardEquipmentSlot = 11;
inline constexpr int kPentagramEquipmentSlot = 236;
inline constexpr int kMuunEquipmentSlot = 237;
inline constexpr int kMaxItemGroup = 15;

/// Per-season UI, class, gear, and slot capability matrix.
struct SeasonCapabilities
{
    int maxBaseClassIndex = 3; // inclusive index into BaseCharacterClass
    int maxWingTier = 2;
    bool allowThirdJob = false;
    bool allowMasterTree = false;
    bool allowSocketItems = false;
    bool allowHarmonyOptions = false;
    bool allowPentagramSlot = false;
    bool allowMuunSlot = false;
    bool allowAutoPlayUi = false;
    bool allowEndgameUi = false;
};

/// Tooltip option flags before season-capability masking.
struct ItemTooltipOptionFlags
{
    bool hasExcellent = false;
    bool hasAncient = false;
    bool hasHarmony = false;
    bool hasSocket = false;
    bool hasPentagram = false;
    bool hasMuun = false;
    bool hasEndTime = false;
};

/// Returns the capability matrix for `season`.
[[nodiscard]] SeasonCapabilities GetSeasonCapabilities(SeasonProfile season) noexcept;

/// Returns true if `baseClass` is unlocked for character creation / rendering in `season`.
[[nodiscard]] bool IsClassVisibleInSeason(SeasonProfile season, BaseCharacterClass baseClass) noexcept;

/// Validates a raw network class byte (base class = `rawClass & 0x07`, job bits = `(rawClass >> 3) & 0x03`)
/// against `season` so invalid/future season packets never out-of-bounds index class tables.
[[nodiscard]] bool IsRawClassCodeValidForSeason(SeasonProfile season, std::uint8_t rawClassCode) noexcept;

/// Validates an equipment slot index for `season` (0..11 standard; Pentagram/Muun only on Season 9).
[[nodiscard]] bool IsEquipmentSlotValidForSeason(SeasonProfile season, int slotIndex) noexcept;

/// Validates a Wing tier (1..3) for `season` (Classic 0.97d caps at Wing 2; S6.3/S9/Arena cap at Wing 3).
[[nodiscard]] bool IsWingTierAllowedInSeason(SeasonProfile season, int wingTier) noexcept;

/// Validates an item group index (`0..15`) against bounds.
[[nodiscard]] bool IsItemGroupValidForSeason(SeasonProfile season, int itemGroup) noexcept;

/// Masks out item tooltip option flags unsupported by `season` so tooltips never render broken rows.
[[nodiscard]] ItemTooltipOptionFlags SanitizeTooltipOptionsForSeason(
    SeasonProfile season,
    const ItemTooltipOptionFlags& raw) noexcept;
} // namespace GameLogic::SeasonNine
