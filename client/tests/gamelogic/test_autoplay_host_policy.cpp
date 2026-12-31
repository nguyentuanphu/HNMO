#include "doctest.h"

#include "GameLogic/Automation/AutoPlayHostPolicy.h"

#include <string>

namespace
{
using namespace GameLogic::Automation;

std::string MakePolicyJson(std::string_view realmKey,
                           std::string_view tierMode,
                           bool enabled,
                           bool offAttackEnabled,
                           bool classicLockedOff = true,
                           bool neverDropProtected = true)
{
    std::string presets = "{";
    const auto allPresets = DefaultClassPresets();
    for (std::size_t i = 0; i < allPresets.size(); ++i)
    {
        const auto& p = allPresets[i];
        if (i > 0)
            presets += ",";
        presets += "\"" + std::string(FormatAutoPlayClassCode(p.classCode)) + "\":{";
        presets += "\"classCode\":\"" + std::string(FormatAutoPlayClassCode(p.classCode)) + "\",";
        presets += "\"displayLabelEn\":\"" + p.displayLabelEn + "\",";
        presets += "\"displayLabelVi\":\"" + p.displayLabelVi + "\",";
        presets += "\"mirroredBaseClassNumbers\":[";
        for (std::size_t j = 0; j < p.mirroredBaseClassNumbers.size(); ++j)
            presets += (j ? "," : "") + std::to_string(p.mirroredBaseClassNumbers[j]);
        presets += "],\"availableOnRealms\":[\"s6\",\"s9\",\"arena\"],";
        presets += "\"skillRotationSlots\":[{\"slotIndex\":0,\"role\":\"primary\",\"skillId\":0,"
                   "\"intervalSeconds\":0,\"condition\":\"always\",\"conditionValue\":0}],";
        presets += "\"buffRefreshThresholds\":[],";
        presets += "\"healPotionThresholdPercent\":" + std::to_string(p.healPotionThresholdPercent) + ",";
        presets += "\"manaPotionThresholdPercent\":" + std::to_string(p.manaPotionThresholdPercent) + ",";
        presets += "\"sdPotionThresholdPercent\":" + std::to_string(p.sdPotionThresholdPercent) + ",";
        presets += "\"healSkillThresholdPercent\":" + std::to_string(p.healSkillThresholdPercent) + ",";
        presets += "\"partyHealThresholdPercent\":" + std::to_string(p.partyHealThresholdPercent) + ",";
        presets += "\"rangeTiles\":" + std::to_string(p.rangeTiles) + ",";
        presets += "\"fallbackBasicAttack\":true,";
        presets += std::string("\"useCombo\":") + (p.useCombo ? "true" : "false") + ",";
        presets += "\"retreatHpPercent\":" + std::to_string(p.retreatHpPercent) + "}";
    }
    presets += "}";

    std::string json = "{";
    json += "\"schemaVersion\":1,";
    json += "\"realmKey\":\"" + std::string(realmKey) + "\",";
    json += "\"tierMode\":\"" + std::string(tierMode) + "\",";
    json += std::string("\"enabled\":") + (enabled ? "true," : "false,");
    json += std::string("\"classicAutoPlayLockedOff\":") + (classicLockedOff ? "true," : "false,");
    json += "\"unifiedSingleWindow\":true,\"paidLockActive\":false,\"enforceFeatureGates\":false,";
    json += "\"hostLimits\":{\"minLevel\":1,\"maxLevel\":400,\"zenCostPerInterval\":0,"
            "\"chargeIntervalMinutes\":5,\"vipTierAllowed\":\"all\","
            "\"allowedRealms\":[\"s6\",\"s9\",\"arena\"],\"allowedMapIds\":[],\"blockedMapIds\":[40],"
            "\"maxHuntingRangeTiles\":6,\"maxObtainRangeTiles\":8,\"enforceServerSideSanitization\":true},";
    json += "\"featureAccess\":{\"sparkleGuide\":\"free\",\"extrasTown\":\"free\",\"manaSdPotions\":\"free\","
            "\"jewelDeposit\":\"free\",\"targetPriority\":\"free\",\"patrol\":\"free\","
            "\"survival\":\"free\",\"bossFocus\":\"free\",\"presetsAndStats\":\"free\","
            "\"stopTimer\":\"free\",\"alerts\":\"free\",\"hudBar\":\"free\","
            "\"autoPickSkills\":\"free\",\"partySupport\":\"free\",\"partyHeal\":\"free\","
            "\"autoRepair\":\"free\",\"selfDefense\":\"free\"},";
    json += "\"classPresets\":" + presets + ",";
    json += "\"offAttack\":{\"enabled\":" + std::string(offAttackEnabled ? "true" : "false") +
            ",\"maxContinuousHours\":6,\"dailyMaxHours\":12,\"allowedMapIds\":[],\"blockedMapIds\":[40],"
            "\"disconnectOnBagFullOrDeath\":true,\"requireMinimumFreeBagSlots\":4,"
            "\"maxOfflineAccountsPerAddressHash\":2},";
    json += "\"smartLootFilter\":{\"categories\":{\"zen\":\"pick\",\"jewels\":\"pick\","
            "\"excellent\":\"pick\",\"ancient\":\"pick\",\"socket\":\"pick\",\"quest\":\"pick\","
            "\"event\":\"pick\",\"consumables\":\"ignore\"},"
            "\"minItemLevel\":0,\"minExcellentOptions\":1,\"minFreeSlotsReserve\":4,"
            "\"neverDropProtectedItems\":" +
            std::string(neverDropProtected ? "true" : "false") +
            ",\"obtainRangeTiles\":6,\"prioritizeRareDrops\":true,\"autoDepositJewels\":false,"
            "\"customIncludeKeywords\":[\"Feather\"],\"customExcludeKeywords\":[\"Broken\"]},";
    json += "\"revision\":1,\"updatedAt\":\"2026-12-30T03:00:00Z\",\"updatedBy\":\"admin\"}";
    return json;
}
} // namespace

TEST_CASE("AP-01/02 Classic 0.97d AutoPlay & Off-Attack permanently locked OFF [gamelogic][autoplay]")
{
    const auto classicDefault = DefaultAutoPlayHostPolicy("classic", AutoPlayTierMode::Ultimate, true);
    CHECK(classicDefault.tierMode == AutoPlayTierMode::Classic);
    CHECK_FALSE(classicDefault.enabled);
    CHECK_FALSE(classicDefault.offAttack.enabled);
    CHECK(classicDefault.classicAutoPlayLockedOff);
    CHECK(ValidateAutoPlayHostPolicy(classicDefault).valid);

    const auto actClassic = EvaluateAutoPlayClientActivation(classicDefault, 0, 100, 2, 20, true);
    CHECK_FALSE(actClassic.allowed);
    CHECK_FALSE(actClassic.uiVisible);
    CHECK_FALSE(actClassic.offAttackAllowed);
    CHECK(actClassic.reasonCode == "classic_autoplay_locked_off");

    // Attempting to enable AutoPlay or Off-Attack on Classic fails schema & validator closed.
    AutoPlayPolicyValidationResult res;
    CHECK_FALSE(ParseAutoPlayHostPolicyJson(MakePolicyJson("classic", "Classic", true, false), &res).has_value());
    CHECK(res.reasonCode == "classic_autoplay_locked_off");
    CHECK_FALSE(ParseAutoPlayHostPolicyJson(MakePolicyJson("classic", "Standard", false, false), &res).has_value());
    CHECK(res.reasonCode == "classic_tier_required");
    CHECK_FALSE(ParseAutoPlayHostPolicyJson(MakePolicyJson("s6", "Classic", false, true), &res).has_value());
    CHECK(res.reasonCode == "classic_autoplay_locked_off");
    CHECK_FALSE(ParseAutoPlayHostPolicyJson(MakePolicyJson("s6", "Standard", true, false, false), &res).has_value());
    CHECK(res.reasonCode == "classic_lock_flag_disabled");

    // Defense in depth: EnforceClassicAutoPlayGuard strips forced flags even on tampered structs.
    AutoPlayHostPolicy tampered = DefaultAutoPlayHostPolicy("s6", AutoPlayTierMode::Ultimate, true);
    tampered.realmKey = "classic";
    tampered.offAttack.enabled = true;
    tampered.hostLimits.allowedRealms.push_back("classic");
    const auto guarded = EnforceClassicAutoPlayGuard(tampered);
    CHECK(guarded.tierMode == AutoPlayTierMode::Classic);
    CHECK_FALSE(guarded.enabled);
    CHECK_FALSE(guarded.offAttack.enabled);
    CHECK(ValidateAutoPlayHostPolicy(guarded).valid);
}

TEST_CASE("AP-03 All 7 class presets (DW/DK/ELF/MG/DL/SUM/RF) with clean generic EN/VI labels [gamelogic][autoplay]")
{
    const auto presets = DefaultClassPresets();
    REQUIRE(presets.size() == 7);

    // Exact canonical order and clean generic EN/VI labels without copyrighted strings or URLs.
    CHECK(presets[0].classCode == AutoPlayClassCode::DW);
    CHECK(presets[0].displayLabelEn == "Arcane Mage");
    CHECK(presets[1].classCode == AutoPlayClassCode::DK);
    CHECK(presets[1].useCombo);
    CHECK(presets[2].classCode == AutoPlayClassCode::ELF);
    CHECK(presets[2].partyHealThresholdPercent == 60);
    CHECK(presets[3].classCode == AutoPlayClassCode::MG);
    CHECK(presets[4].classCode == AutoPlayClassCode::DL);
    CHECK(presets[5].classCode == AutoPlayClassCode::SUM);
    CHECK(presets[5].healSkillThresholdPercent == 55);
    CHECK(presets[6].classCode == AutoPlayClassCode::RF);

    for (const auto& p : presets)
    {
        CHECK_FALSE(p.displayLabelEn.empty());
        CHECK_FALSE(p.displayLabelVi.empty());
        CHECK(p.displayLabelEn.find("http") == std::string::npos);
        CHECK(p.displayLabelVi.find("http") == std::string::npos);
        CHECK_FALSE(p.skillRotationSlots.empty());
    }

    // Mirrored BotClassNumbers lookup & Classic realm class availability check.
    CHECK(ClassCodeFromCharacterClassNumber(2) == AutoPlayClassCode::DW);
    CHECK(ClassCodeFromCharacterClassNumber(25) == AutoPlayClassCode::RF);
    CHECK(IsClassAllowedOnRealm(AutoPlayClassCode::DW, "classic"));
    CHECK_FALSE(IsClassAllowedOnRealm(AutoPlayClassCode::DL, "classic"));
    CHECK_FALSE(IsClassAllowedOnRealm(AutoPlayClassCode::SUM, "classic"));
    CHECK_FALSE(IsClassAllowedOnRealm(AutoPlayClassCode::RF, "classic"));
    CHECK(IsClassAllowedOnRealm(AutoPlayClassCode::RF, "s6"));

    // Parse full Standard s6 policy JSON and verify map/Off-Attack activation rules.
    AutoPlayPolicyValidationResult parsedRes;
    const auto s6Policy = ParseAutoPlayHostPolicyJson(MakePolicyJson("s6", "Standard", true, true), &parsedRes);
    REQUIRE(s6Policy.has_value());
    CHECK(parsedRes.valid);
    CHECK(EvaluateAutoPlayClientActivation(*s6Policy, 0, 120, 0, 10, true).offAttackAllowed);
    CHECK(EvaluateAutoPlayClientActivation(*s6Policy, 40, 120, 0, 10, false).reasonCode == "map_blocked");
    CHECK(EvaluateAutoPlayClientActivation(*s6Policy, 0, 120, 0, 2, true).reasonCode == "insufficient_bag_slots");
}

TEST_CASE("AP-05 Smart Loot Filter 8 categories, thresholds, and neverDropProtectedItems guard [gamelogic][autoplay]")
{
    const auto cats = AllLootCategories();
    REQUIRE(cats.size() == 8);
    for (const auto cat : cats)
    {
        const auto lbl = GetLootCategoryLabel(cat);
        CHECK_FALSE(lbl.labelEn.empty());
        CHECK_FALSE(lbl.labelVi.empty());
    }

    AutoPlayPolicyValidationResult badLoot;
    CHECK_FALSE(ParseAutoPlayHostPolicyJson(MakePolicyJson("s6", "Ultimate", true, false, true, false), &badLoot).has_value());
    CHECK(badLoot.reasonCode == "protected_drop_guard_disabled");

    const auto policy = ParseAutoPlayHostPolicyJson(MakePolicyJson("s6", "Ultimate", true, false));
    REQUIRE(policy.has_value());
    SmartLootFilterConfig filter = policy->smartLootFilter;
    filter.minItemLevel = 5;
    filter.minExcellentOptions = 2;

    // Excluded keyword wins immediately.
    LootCandidateItem brokenJewel{LootCategory::Jewels, "Broken Soul", 0, 0, 2};
    CHECK_FALSE(EvaluateSmartLootPickup(filter, brokenJewel, 10).shouldPick);

    // Custom include overrides ignored category while keeping range/reserve checks.
    LootCandidateItem feather{LootCategory::Consumables, "Lochs Feather", 0, 0, 3};
    CHECK(EvaluateSmartLootPickup(filter, feather, 10).reasonCode == "picked_custom_include");
    CHECK_FALSE(EvaluateSmartLootPickup(filter, feather, 4).shouldPick); // reserve = 4

    // Zen exempts bag slot reserve check.
    LootCandidateItem zen{LootCategory::Zen, "Zen", 0, 0, 2};
    CHECK(EvaluateSmartLootPickup(filter, zen, 0).shouldPick);

    // Excellent checks minExcellentOptions + minItemLevel, and rare priority orders Ancient > Jewels > Excellent.
    LootCandidateItem weakExl{LootCategory::Excellent, "Bronze Helm", 5, 1, 2};
    CHECK_FALSE(EvaluateSmartLootPickup(filter, weakExl, 10).shouldPick);
    LootCandidateItem strongExl{LootCategory::Excellent, "Dragon Armor", 7, 2, 2};
    LootCandidateItem ancientItem{LootCategory::Ancient, "Sacred Boots", 5, 0, 2};
    const auto exlPick = EvaluateSmartLootPickup(filter, strongExl, 10);
    const auto ancPick = EvaluateSmartLootPickup(filter, ancientItem, 10);
    CHECK(exlPick.shouldPick);
    CHECK(ancPick.shouldPick);
    CHECK(ancPick.priorityScore > exlPick.priorityScore);

    // Protected, equipped, quest, ancient, and socketed items cannot be dropped or vendored.
    LootCandidateItem normalJunk{LootCategory::Consumables, "Apple", 0, 0, 0, false, false, false, false, false};
    LootCandidateItem equippedGear{LootCategory::Excellent, "Wing", 9, 2, 0, false, true, false, false, false};
    LootCandidateItem socketGear{LootCategory::Socket, "Crimson Staff", 6, 0, 0, false, false, false, false, true};
    std::string reason;
    CHECK(CanDisposeItemSafely(filter, normalJunk, &reason));
    CHECK_FALSE(CanDisposeItemSafely(filter, equippedGear, &reason));
    CHECK(reason == "protected_equipped_item");
    CHECK_FALSE(CanDisposeItemSafely(filter, ancientItem, &reason));
    CHECK(reason == "protected_ancient_item");
    CHECK_FALSE(CanDisposeItemSafely(filter, socketGear, &reason));
    CHECK(reason == "protected_socket_item");
}
