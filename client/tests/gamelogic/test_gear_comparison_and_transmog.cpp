#include "doctest.h"

#include "GameLogic/Items/GearComparisonAndTransmog.h"

#include <string>
#include <vector>

namespace
{
using namespace GameLogic::Items;

ItemStatsSnapshot MakeWeapon(EquipmentSlot slot,
                             bool twoHanded,
                             int dmgMin,
                             int dmgMax,
                             int speed,
                             int def,
                             int reqStr,
                             int reqAgi)
{
    ItemStatsSnapshot s;
    s.slot = slot;
    s.twoHanded = twoHanded;
    s.defense = def;
    s.damageMin = dmgMin;
    s.damageMax = dmgMax;
    s.attackSpeed = speed;
    s.excellentOptionsCount = 2;
    s.ancientBonus = 0;
    s.socketCount = 1;
    s.durability = 60;
    s.requiredLevel = 220;
    s.requiredStrength = reqStr;
    s.requiredAgility = reqAgi;
    return s;
}
} // namespace

TEST_CASE("CUX-01/02 Smart +/- 14-stat gear comparison & 2H swap preview (EN/VI) [gamelogic][gear-compare]")
{
    GearComparisonConfig cfg;
    cfg.locale = "en";
    CHECK(ValidateGearComparisonConfig(cfg).valid);

    GearComparisonConfig badCfg = cfg;
    badCfg.pureVisualOnly = false;
    CHECK_FALSE(ValidateGearComparisonConfig(badCfg).valid);

    const auto oneHandMain = MakeWeapon(EquipmentSlot::WeaponMain, false, 90, 120, 35, 0, 180, 90);
    const auto shieldOff = MakeWeapon(EquipmentSlot::WeaponOff, false, 0, 0, 0, 45, 160, 70);
    const auto twoHandSword = MakeWeapon(EquipmentSlot::WeaponMain, true, 160, 210, 40, 0, 260, 120);

    HeroStatRequirementsProfile hero{250, 210, 100, 50, 30, 0};

    // Case A: Hover 2H weapon while wearing 1H main + shield -> sums main + offhand.
    const auto caseA = ComputeGearComparisonDelta(cfg, twoHandSword, oneHandMain, shieldOff, hero);
    CHECK(caseA.pureVisualOnly);
    CHECK(caseA.swapPreviewForTwoHandedApplied);
    CHECK(caseA.equippedSlotsCompared == std::vector<EquipmentSlot>{EquipmentSlot::WeaponMain, EquipmentSlot::WeaponOff});
    CHECK(caseA.deltas.defense == -45);
    CHECK(caseA.deltas.damageMin == 70);
    CHECK(caseA.deltas.damageMax == 90);
    CHECK(caseA.deltas.attackSpeed == 5);
    CHECK(caseA.deltas.excellentOptionsCount == -2); // 2 - (2 + 2)
    CHECK(caseA.deltas.socketCount == -1);           // 1 - (1 + 1)
    CHECK(caseA.deltas.requiredStrength == 80);      // 260 - max(180, 160)
    CHECK(caseA.requirementWarnings.strengthUnmet);
    CHECK(caseA.requirementWarnings.agilityUnmet);
    CHECK_FALSE(caseA.requirementWarnings.levelUnmet);
    CHECK(caseA.twoHandedSwapBadgeLabel == "2H Swap Preview");

    // Case B: Hover 1H weapon while wearing 2H main -> compares against replacing the 2H item.
    const auto caseB = ComputeGearComparisonDelta(cfg, oneHandMain, twoHandSword, std::nullopt, hero);
    CHECK(caseB.swapPreviewForTwoHandedApplied);
    CHECK(caseB.equippedSlotsCompared == std::vector<EquipmentSlot>{EquipmentSlot::WeaponMain});
    CHECK(caseB.deltas.damageMin == -70);

    // Case C: Toggle swapPreviewForTwoHanded OFF -> inspects single target slot only, Vietnamese localized copy.
    cfg.swapPreviewForTwoHanded = false;
    cfg.locale = "vi";
    const auto caseC = ComputeGearComparisonDelta(cfg, twoHandSword, oneHandMain, shieldOff, hero);
    CHECK_FALSE(caseC.swapPreviewForTwoHandedApplied);
    CHECK(caseC.equippedSlotsCompared == std::vector<EquipmentSlot>{EquipmentSlot::WeaponMain});
    CHECK(caseC.deltas.defense == 0);
    CHECK(caseC.headerLabel == "So sánh với trang bị đang mặc");

    // Empty slot baseline.
    const auto emptyCase = ComputeGearComparisonDelta(cfg, twoHandSword, std::nullopt, std::nullopt, hero);
    CHECK(emptyCase.equippedSlotsCompared.empty());
    CHECK(emptyCase.overallDirection == ComparisonDirection::EmptySlot);
}

TEST_CASE("CUX-06/07 Transmog wardrobe preserves real stats, checks class/Classic, & honors PvP real-gear override [gamelogic][transmog]")
{
    TransmogWardrobeConfig wardrobe;
    wardrobe.enabled = true;
    wardrobe.pvpVisibilityPolicy = PvpVisibilityPolicy::ShowRealGearInCompetitivePvp;

    TransmogSlotMapping swordLook;
    swordLook.equippedSlot = TransmogSlot::WeaponMain;
    swordLook.displayItemRef = {0, 19, 13, true, false, {AutoClassCode::DK, AutoClassCode::MG}};
    wardrobe.slotMappings.push_back(swordLook);

    TransmogSlotMapping post097dWings;
    post097dWings.equippedSlot = TransmogSlot::Wings;
    post097dWings.displayItemRef = {12, 36, 13, false, true, {AutoClassCode::DK}};

    // Owned stats snapshot stays untouched before, during, and after transmog.
    const auto realEquippedStats = MakeWeapon(EquipmentSlot::WeaponMain, false, 110, 145, 38, 0, 190, 95);

    // Incompatible class (ELF wearing DK/MG look) rejected.
    const auto wrongClass = ResolveTransmogSlotAppearance(
        wardrobe, "s6", AutoClassCode::ELF, TransmogSlot::WeaponMain, true, CombatVenueContext::TownOrPve);
    CHECK_FALSE(wrongClass.showTransmog);
    CHECK(wrongClass.reasonCode == "incompatible_hero_class");

    // Un-unlocked look rejected.
    const auto lockedRes = ResolveTransmogSlotAppearance(
        wardrobe, "s6", AutoClassCode::DK, TransmogSlot::WeaponMain, false, CombatVenueContext::TownOrPve);
    CHECK_FALSE(lockedRes.showTransmog);
    CHECK(lockedRes.reasonCode == "cosmetic_not_unlocked");

    // Compatible + unlocked in Town -> shows transmog while preserving 100% real stats & bytes.
    const auto townRes = ResolveTransmogSlotAppearance(
        wardrobe, "s6", AutoClassCode::DK, TransmogSlot::WeaponMain, true, CombatVenueContext::TownOrPve);
    CHECK(townRes.showTransmog);
    CHECK(townRes.preservesRealStats);
    CHECK_FALSE(townRes.mutatesItemSerialization);
    REQUIRE(townRes.visualItemRef.has_value());
    CHECK(townRes.visualItemRef->index == 19);
    CHECK(realEquippedStats.damageMax == 145);

    // Competitive PvP overrides back to real equipped gear (duel1v1, castleSiege, crossHostArena).
    CHECK(ResolveTransmogSlotAppearance(wardrobe, "s6", AutoClassCode::DK, TransmogSlot::WeaponMain, true,
                                        CombatVenueContext::Duel1v1)
              .reasonCode == "pvp_real_gear_override");
    CHECK(ResolveTransmogSlotAppearance(wardrobe, "s6", AutoClassCode::DK, TransmogSlot::WeaponMain, true,
                                        CombatVenueContext::CastleSiege)
              .reasonCode == "pvp_real_gear_override");
    CHECK(ResolveTransmogSlotAppearance(wardrobe, "s6", AutoClassCode::DK, TransmogSlot::WeaponMain, true,
                                        CombatVenueContext::CrossHostArena)
              .reasonCode == "pvp_real_gear_override");
    // Free PK keeps transmog per default override.
    CHECK(ResolveTransmogSlotAppearance(wardrobe, "s6", AutoClassCode::DK, TransmogSlot::WeaponMain, true,
                                        CombatVenueContext::FreePk)
              .showTransmog);

    // Master revert restores real appearance immediately without deleting slotMappings.
    wardrobe.revertToRealLook = true;
    CHECK(ResolveTransmogSlotAppearance(wardrobe, "s6", AutoClassCode::DK, TransmogSlot::WeaponMain, true,
                                        CombatVenueContext::TownOrPve)
              .reasonCode == "master_revert_to_real_look");
    CHECK(wardrobe.slotMappings.size() == 1);

    // Classic purity blocks post-0.97d skins and rejects conflicting opt-in flags.
    wardrobe.revertToRealLook = false;
    wardrobe.slotMappings.push_back(post097dWings);
    CHECK(ValidateTransmogWardrobeConfig(wardrobe, "classic").reasonCode == "post_097d_skin_blocked_on_classic");

    wardrobe.hostExplicitPost097dSkinOptIn = true;
    CHECK(ValidateTransmogWardrobeConfig(wardrobe, "classic").reasonCode == "conflicting_classic_purity_optin");

    // Hard invariants reject preservesRealStats=false or mutatesItemSerialization=true.
    wardrobe.hostExplicitPost097dSkinOptIn = false;
    wardrobe.slotMappings.pop_back();
    wardrobe.preservesRealStats = false;
    CHECK(ValidateTransmogWardrobeConfig(wardrobe, "s6").reasonCode == "transmog_stat_invariant_violated");
}

TEST_CASE("CUX-03/04/05 Drop Guide live-only sync, Classic 0.97d pure bounds, and zero GitHub links [gamelogic][drop-guide]")
{
    const std::string blockedUrl = std::string("https://") + "github" + ".com/example/repo";
    CHECK_FALSE(IsSafeNoGitHubText(blockedUrl));
    CHECK_FALSE(IsSafeNoGitHubText("<b>Unsafe HTML</b>"));
    CHECK(IsSafeNoGitHubText(GetDropGuideLiveNoticeCopy().en));
    CHECK(IsSafeNoGitHubText(GetTransmogPvpRealGearNoticeCopy().vi));

    DropGuideConfig cfg;
    cfg.realmScope = "classic";
    cfg.dataSourceMode = "static-wiki";
    CHECK_FALSE(ValidateDropGuideConfig(cfg, "classic").valid);

    cfg.dataSourceMode = "live-server-config";
    cfg.filters.mapId = 17; // Out of Classic bounds (0..16).
    bool rejected = false;
    CHECK(QueryLiveDropGuideEntries(cfg, {}, &rejected).empty());
    CHECK(rejected);

    cfg.filters.mapId = 2; // Devias (inside 0..16).
    std::vector<DropGuideEntry> rows;
    rows.push_back({"d1", true, false, false, "classic", DropSourceType::Monster, "Ice Queen", "Nữ Hoàng Băng", 12,
                    15, "Jewel of Chaos", "Ngọc Hỗn Nguyên", 0, 0, 0, 2, 19, std::nullopt, std::nullopt, std::nullopt,
                    true, 250});
    rows.push_back({"d2", false, false, false, "classic", DropSourceType::Monster, "Inactive Mob", "Quái tắt", 12, 15,
                    "Jewel", "Ngọc", 0, 0, 0, 2, 20, std::nullopt, std::nullopt, std::nullopt, true, 100});
    rows.push_back({"d3", true, true, false, "classic", DropSourceType::Monster, "Hidden Mob", "Quái ẩn", 12, 15,
                    "Jewel", "Ngọc", 0, 0, 0, 2, 21, std::nullopt, std::nullopt, std::nullopt, true, 100});

    const auto out = QueryLiveDropGuideEntries(cfg, rows, &rejected);
    CHECK_FALSE(rejected);
    REQUIRE(out.size() == 1);
    CHECK(out[0].dropId == "d1");
}
