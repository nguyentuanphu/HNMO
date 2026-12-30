// Tests for CL-119c: Desktop C++ Multi-Season Class & Slot Visibility Guard.

#include "doctest.h"

#include "GameLogic/SeasonNine/MultiSeasonClassAndSlotGuard.h"

using namespace GameLogic::SeasonNine;

TEST_CASE("CL119c Classic 0.97d restricts classes, wings, slots, and AutoPlay/Endgame UI")
{
    const SeasonCapabilities caps = GetSeasonCapabilities(SeasonProfile::Classic097d);
    CHECK(caps.maxWingTier == 2);
    CHECK_FALSE(caps.allowThirdJob);
    CHECK_FALSE(caps.allowAutoPlayUi);
    CHECK_FALSE(caps.allowEndgameUi);

    CHECK(IsClassVisibleInSeason(SeasonProfile::Classic097d, BaseCharacterClass::DarkWizard));
    CHECK(IsClassVisibleInSeason(SeasonProfile::Classic097d, BaseCharacterClass::MagicGladiator));
    CHECK_FALSE(IsClassVisibleInSeason(SeasonProfile::Classic097d, BaseCharacterClass::DarkLord));
    CHECK_FALSE(IsClassVisibleInSeason(SeasonProfile::Classic097d, BaseCharacterClass::Summoner));
    CHECK_FALSE(IsClassVisibleInSeason(SeasonProfile::Classic097d, BaseCharacterClass::RageFighter));

    // Rejects 3rd job bit (0x10) and DL/Summoner/RF raw class bytes on Classic 0.97d.
    CHECK(IsRawClassCodeValidForSeason(SeasonProfile::Classic097d, 0x01u));
    CHECK_FALSE(IsRawClassCodeValidForSeason(SeasonProfile::Classic097d, 0x11u));
    CHECK_FALSE(IsRawClassCodeValidForSeason(SeasonProfile::Classic097d, 0x04u));

    CHECK(IsWingTierAllowedInSeason(SeasonProfile::Classic097d, 2));
    CHECK_FALSE(IsWingTierAllowedInSeason(SeasonProfile::Classic097d, 3));
    CHECK_FALSE(IsEquipmentSlotValidForSeason(SeasonProfile::Classic097d, kPentagramEquipmentSlot));
    CHECK_FALSE(IsEquipmentSlotValidForSeason(SeasonProfile::Classic097d, kMuunEquipmentSlot));
}

TEST_CASE("CL119c Season 6.3, Season 9, and Arena enforce class, slot, and wing bounds")
{
    for (const SeasonProfile s : {SeasonProfile::SeasonSixThree, SeasonProfile::SeasonNine, SeasonProfile::Arena})
    {
        CHECK(IsClassVisibleInSeason(s, BaseCharacterClass::RageFighter));
        CHECK(IsRawClassCodeValidForSeason(s, 0x16u));
        CHECK(IsWingTierAllowedInSeason(s, 3));
        CHECK_FALSE(IsWingTierAllowedInSeason(s, 4));
        CHECK_FALSE(IsRawClassCodeValidForSeason(s, 0x07u)); // out-of-range base class
    }

    CHECK_FALSE(IsEquipmentSlotValidForSeason(SeasonProfile::SeasonSixThree, kPentagramEquipmentSlot));
    CHECK_FALSE(IsEquipmentSlotValidForSeason(SeasonProfile::SeasonSixThree, kMuunEquipmentSlot));
    CHECK(IsEquipmentSlotValidForSeason(SeasonProfile::SeasonNine, kPentagramEquipmentSlot));
    CHECK(IsEquipmentSlotValidForSeason(SeasonProfile::SeasonNine, kMuunEquipmentSlot));
    CHECK_FALSE(IsEquipmentSlotValidForSeason(SeasonProfile::Arena, kPentagramEquipmentSlot));
    CHECK_FALSE(IsEquipmentSlotValidForSeason(SeasonProfile::SeasonNine, -1));
    CHECK_FALSE(IsEquipmentSlotValidForSeason(SeasonProfile::SeasonNine, 999));
}

TEST_CASE("CL119c Item group bounds and tooltip option masking protect against invalid season packets")
{
    CHECK(IsItemGroupValidForSeason(SeasonProfile::Classic097d, 0));
    CHECK(IsItemGroupValidForSeason(SeasonProfile::SeasonNine, 15));
    CHECK_FALSE(IsItemGroupValidForSeason(SeasonProfile::SeasonNine, -1));
    CHECK_FALSE(IsItemGroupValidForSeason(SeasonProfile::SeasonNine, 16));

    const ItemTooltipOptionFlags raw{true, true, true, true, true, true, true};
    const ItemTooltipOptionFlags classicMasked = SanitizeTooltipOptionsForSeason(SeasonProfile::Classic097d, raw);
    CHECK(classicMasked.hasExcellent);
    CHECK(classicMasked.hasAncient);
    CHECK(classicMasked.hasEndTime);
    CHECK_FALSE(classicMasked.hasHarmony);
    CHECK_FALSE(classicMasked.hasSocket);
    CHECK_FALSE(classicMasked.hasPentagram);
    CHECK_FALSE(classicMasked.hasMuun);

    const ItemTooltipOptionFlags s9Masked = SanitizeTooltipOptionsForSeason(SeasonProfile::SeasonNine, raw);
    CHECK(s9Masked.hasPentagram);
    CHECK(s9Masked.hasMuun);
    CHECK(s9Masked.hasSocket);
}
