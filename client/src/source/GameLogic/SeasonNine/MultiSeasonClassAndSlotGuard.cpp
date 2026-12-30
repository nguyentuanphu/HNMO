// <copyright file="MultiSeasonClassAndSlotGuard.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "GameLogic/SeasonNine/MultiSeasonClassAndSlotGuard.h"

namespace GameLogic::SeasonNine
{
SeasonCapabilities GetSeasonCapabilities(SeasonProfile season) noexcept
{
    switch (season)
    {
    case SeasonProfile::Classic097d:
        return SeasonCapabilities{
            .maxBaseClassIndex = static_cast<int>(BaseCharacterClass::MagicGladiator),
            .maxWingTier = 2,
            .allowThirdJob = false,
            .allowMasterTree = false,
            .allowSocketItems = false,
            .allowHarmonyOptions = false,
            .allowPentagramSlot = false,
            .allowMuunSlot = false,
            .allowAutoPlayUi = false,
            .allowEndgameUi = false,
        };
    case SeasonProfile::SeasonSixThree:
        return SeasonCapabilities{
            .maxBaseClassIndex = static_cast<int>(BaseCharacterClass::RageFighter),
            .maxWingTier = 3,
            .allowThirdJob = true,
            .allowMasterTree = true,
            .allowSocketItems = true,
            .allowHarmonyOptions = true,
            .allowPentagramSlot = false,
            .allowMuunSlot = false,
            .allowAutoPlayUi = true,
            .allowEndgameUi = true,
        };
    case SeasonProfile::SeasonNine:
        return SeasonCapabilities{
            .maxBaseClassIndex = static_cast<int>(BaseCharacterClass::RageFighter),
            .maxWingTier = 3,
            .allowThirdJob = true,
            .allowMasterTree = true,
            .allowSocketItems = true,
            .allowHarmonyOptions = true,
            .allowPentagramSlot = true,
            .allowMuunSlot = true,
            .allowAutoPlayUi = true,
            .allowEndgameUi = true,
        };
    case SeasonProfile::Arena:
        return SeasonCapabilities{
            .maxBaseClassIndex = static_cast<int>(BaseCharacterClass::RageFighter),
            .maxWingTier = 3,
            .allowThirdJob = true,
            .allowMasterTree = true,
            .allowSocketItems = true,
            .allowHarmonyOptions = true,
            .allowPentagramSlot = false,
            .allowMuunSlot = false,
            .allowAutoPlayUi = false,
            .allowEndgameUi = true,
        };
    }

    return SeasonCapabilities{};
}

bool IsClassVisibleInSeason(SeasonProfile season, BaseCharacterClass baseClass) noexcept
{
    const int idx = static_cast<int>(baseClass);
    if (idx < 0 || idx > static_cast<int>(BaseCharacterClass::RageFighter))
    {
        return false;
    }

    return idx <= GetSeasonCapabilities(season).maxBaseClassIndex;
}

bool IsRawClassCodeValidForSeason(SeasonProfile season, std::uint8_t rawClassCode) noexcept
{
    const int baseIndex = static_cast<int>(rawClassCode & 0x07u);
    if (baseIndex > static_cast<int>(BaseCharacterClass::RageFighter))
    {
        return false;
    }

    const SeasonCapabilities caps = GetSeasonCapabilities(season);
    if (baseIndex > caps.maxBaseClassIndex)
    {
        return false;
    }

    const bool isThirdJob = (rawClassCode & 0x10u) != 0u;
    if (isThirdJob && !caps.allowThirdJob)
    {
        return false;
    }

    return true;
}

bool IsEquipmentSlotValidForSeason(SeasonProfile season, int slotIndex) noexcept
{
    if (slotIndex >= 0 && slotIndex <= kMaxStandardEquipmentSlot)
    {
        return true;
    }

    const SeasonCapabilities caps = GetSeasonCapabilities(season);
    if (slotIndex == kPentagramEquipmentSlot)
    {
        return caps.allowPentagramSlot;
    }
    if (slotIndex == kMuunEquipmentSlot)
    {
        return caps.allowMuunSlot;
    }

    return false;
}

bool IsWingTierAllowedInSeason(SeasonProfile season, int wingTier) noexcept
{
    if (wingTier <= 0)
    {
        return false;
    }
    return wingTier <= GetSeasonCapabilities(season).maxWingTier;
}

bool IsItemGroupValidForSeason(SeasonProfile season, int itemGroup) noexcept
{
    (void)season;
    return itemGroup >= 0 && itemGroup <= kMaxItemGroup;
}

ItemTooltipOptionFlags SanitizeTooltipOptionsForSeason(
    SeasonProfile season,
    const ItemTooltipOptionFlags& raw) noexcept
{
    const SeasonCapabilities caps = GetSeasonCapabilities(season);
    ItemTooltipOptionFlags masked = raw;
    if (!caps.allowHarmonyOptions)
    {
        masked.hasHarmony = false;
    }
    if (!caps.allowSocketItems)
    {
        masked.hasSocket = false;
    }
    if (!caps.allowPentagramSlot)
    {
        masked.hasPentagram = false;
    }
    if (!caps.allowMuunSlot)
    {
        masked.hasMuun = false;
    }
    return masked;
}
} // namespace GameLogic::SeasonNine
