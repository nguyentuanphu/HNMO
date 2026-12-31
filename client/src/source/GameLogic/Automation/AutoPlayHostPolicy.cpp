// <copyright file="AutoPlayHostPolicy.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "GameLogic/Automation/AutoPlayHostPolicy.h"

#include "json.hpp"

#include <algorithm>
#include <cctype>
#include <set>

namespace GameLogic::Automation
{
namespace
{
using nlohmann::json;

bool IsLowerAscii(unsigned char ch)
{
    return ch >= 'a' && ch <= 'z';
}

bool IsDigitAscii(unsigned char ch)
{
    return ch >= '0' && ch <= '9';
}

bool IsUpperAscii(unsigned char ch)
{
    return ch >= 'A' && ch <= 'Z';
}

bool IsValidRealmSlug(std::string_view s)
{
    if (s.size() < 2 || s.size() > 16 || !IsLowerAscii(static_cast<unsigned char>(s[0])))
        return false;
    return std::all_of(s.begin() + 1, s.end(), [](unsigned char ch) {
        return IsLowerAscii(ch) || IsDigitAscii(ch) || ch == '_' || ch == '-';
    });
}

bool IsValidUpdatedBy(std::string_view s)
{
    if (s.empty() || s.size() > 80)
        return false;
    return std::all_of(s.begin(), s.end(), [](unsigned char ch) {
        return IsUpperAscii(ch) || IsLowerAscii(ch) || IsDigitAscii(ch) || ch == '.' || ch == '_' || ch == ':' ||
               ch == '-';
    });
}

bool IsValidEnglishLabel(std::string_view s)
{
    if (s.size() < 2 || s.size() > 48)
        return false;
    return std::all_of(s.begin(), s.end(), [](unsigned char ch) {
        return IsUpperAscii(ch) || IsLowerAscii(ch) || IsDigitAscii(ch) || ch == ' ' || ch == '(' || ch == ')' ||
               ch == '-';
    });
}

bool IsValidLootKeyword(std::string_view s)
{
    if (s.size() < 2 || s.size() > 32)
        return false;
    return std::all_of(s.begin(), s.end(), [](unsigned char ch) {
        return IsUpperAscii(ch) || IsLowerAscii(ch) || IsDigitAscii(ch) || ch == ' ' || ch == '+' || ch == '_' ||
               ch == '-';
    });
}

std::string ToLowerAscii(std::string_view text)
{
    std::string out(text);
    for (char& ch : out)
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    return out;
}

bool ContainsCaseInsensitive(std::string_view haystack, std::string_view needle)
{
    if (needle.empty())
        return false;
    return ToLowerAscii(haystack).find(ToLowerAscii(needle)) != std::string::npos;
}

template <typename T>
bool HasDuplicates(const std::vector<T>& items)
{
    std::set<T> seen(items.begin(), items.end());
    return seen.size() != items.size();
}

std::optional<AutoPlayFeatureMode> ParseFeatureMode(std::string_view text)
{
    if (text == "off")
        return AutoPlayFeatureMode::Off;
    if (text == "free")
        return AutoPlayFeatureMode::Free;
    if (text == "vip_only")
        return AutoPlayFeatureMode::VipOnly;
    if (text == "higher_vip")
        return AutoPlayFeatureMode::HigherVip;
    return std::nullopt;
}

std::optional<VipTierAllowed> ParseVipTierAllowed(std::string_view text)
{
    if (text == "all")
        return VipTierAllowed::All;
    if (text == "vip1_plus")
        return VipTierAllowed::Vip1Plus;
    if (text == "vip2_plus")
        return VipTierAllowed::Vip2Plus;
    return std::nullopt;
}

std::optional<SkillSlotRole> ParseSkillRole(std::string_view text)
{
    if (text == "primary")
        return SkillSlotRole::Primary;
    if (text == "aoe")
        return SkillSlotRole::Aoe;
    if (text == "combo")
        return SkillSlotRole::Combo;
    if (text == "debuff")
        return SkillSlotRole::Debuff;
    if (text == "proc")
        return SkillSlotRole::Proc;
    return std::nullopt;
}

std::optional<SkillSlotCondition> ParseSkillCondition(std::string_view text)
{
    if (text == "always")
        return SkillSlotCondition::Always;
    if (text == "nearby_hostiles_gt_1")
        return SkillSlotCondition::NearbyHostilesGt1;
    if (text == "target_hp_gt_pct")
        return SkillSlotCondition::TargetHpGtPct;
    if (text == "self_attacking")
        return SkillSlotCondition::SelfAttacking;
    if (text == "timer")
        return SkillSlotCondition::Timer;
    return std::nullopt;
}

std::optional<LootAction> ParseLootAction(std::string_view text)
{
    if (text == "pick")
        return LootAction::Pick;
    if (text == "ignore")
        return LootAction::Ignore;
    return std::nullopt;
}

bool HasDisallowedLink(std::string_view s)
{
    const std::string lower = ToLowerAscii(s);
    return lower.find("http://") != std::string::npos || lower.find("https://") != std::string::npos ||
           lower.find("github") != std::string::npos || lower.find('<') != std::string::npos;
}

AutoPlayPolicyValidationResult Fail(std::string_view code, std::string_view en, std::string_view vi)
{
    return {false, std::string(code), std::string(en), std::string(vi)};
}

std::optional<AutoPlaySkillSlot> ParseSkillSlotJson(const json& obj)
{
    if (!obj.is_object() || !obj.contains("slotIndex") || !obj.contains("role") || !obj.contains("skillId") ||
        !obj.contains("intervalSeconds") || !obj.contains("condition") || !obj.contains("conditionValue"))
    {
        return std::nullopt;
    }
    if (!obj["slotIndex"].is_number_integer() || !obj["role"].is_string() || !obj["skillId"].is_number_integer() ||
        !obj["intervalSeconds"].is_number_integer() || !obj["condition"].is_string() ||
        !obj["conditionValue"].is_number_integer())
    {
        return std::nullopt;
    }
    const auto role = ParseSkillRole(obj["role"].get<std::string>());
    const auto cond = ParseSkillCondition(obj["condition"].get<std::string>());
    if (!role || !cond)
        return std::nullopt;

    AutoPlaySkillSlot slot;
    slot.slotIndex = obj["slotIndex"].get<int>();
    slot.role = *role;
    slot.skillId = obj["skillId"].get<int>();
    slot.intervalSeconds = obj["intervalSeconds"].get<int>();
    slot.condition = *cond;
    slot.conditionValue = obj["conditionValue"].get<int>();
    return slot;
}

std::optional<AutoPlayBuffSlot> ParseBuffSlotJson(const json& obj)
{
    if (!obj.is_object() || !obj.contains("slotIndex") || !obj.contains("skillId") ||
        !obj.contains("refreshRemainingSeconds") || !obj.contains("castForParty") || !obj.contains("minIntervalSeconds"))
    {
        return std::nullopt;
    }
    if (!obj["slotIndex"].is_number_integer() || !obj["skillId"].is_number_integer() ||
        !obj["refreshRemainingSeconds"].is_number_integer() || !obj["castForParty"].is_boolean() ||
        !obj["minIntervalSeconds"].is_number_integer())
    {
        return std::nullopt;
    }

    AutoPlayBuffSlot slot;
    slot.slotIndex = obj["slotIndex"].get<int>();
    slot.skillId = obj["skillId"].get<int>();
    slot.refreshRemainingSeconds = obj["refreshRemainingSeconds"].get<int>();
    slot.castForParty = obj["castForParty"].get<bool>();
    slot.minIntervalSeconds = obj["minIntervalSeconds"].get<int>();
    return slot;
}

std::optional<AutoPlayClassPreset> ParseClassPresetJson(AutoPlayClassCode expectedCode, const json& obj)
{
    if (!obj.is_object())
        return std::nullopt;

    static constexpr const char* kRequired[] = {
        "classCode",
        "displayLabelEn",
        "displayLabelVi",
        "mirroredBaseClassNumbers",
        "availableOnRealms",
        "skillRotationSlots",
        "buffRefreshThresholds",
        "healPotionThresholdPercent",
        "manaPotionThresholdPercent",
        "sdPotionThresholdPercent",
        "healSkillThresholdPercent",
        "partyHealThresholdPercent",
        "rangeTiles",
        "fallbackBasicAttack",
        "useCombo",
        "retreatHpPercent",
    };
    for (const char* key : kRequired)
    {
        if (!obj.contains(key))
            return std::nullopt;
    }

    if (!obj["classCode"].is_string() ||
        ParseAutoPlayClassCode(obj["classCode"].get<std::string>()) != expectedCode)
    {
        return std::nullopt;
    }
    if (!obj["displayLabelEn"].is_string() || !obj["displayLabelVi"].is_string() ||
        !obj["mirroredBaseClassNumbers"].is_array() || !obj["availableOnRealms"].is_array() ||
        !obj["skillRotationSlots"].is_array() || !obj["buffRefreshThresholds"].is_array() ||
        !obj["healPotionThresholdPercent"].is_number_integer() ||
        !obj["manaPotionThresholdPercent"].is_number_integer() ||
        !obj["sdPotionThresholdPercent"].is_number_integer() ||
        !obj["healSkillThresholdPercent"].is_number_integer() ||
        !obj["partyHealThresholdPercent"].is_number_integer() || !obj["rangeTiles"].is_number_integer() ||
        !obj["fallbackBasicAttack"].is_boolean() || !obj["useCombo"].is_boolean() ||
        !obj["retreatHpPercent"].is_number_integer())
    {
        return std::nullopt;
    }

    AutoPlayClassPreset preset;
    preset.classCode = expectedCode;
    preset.displayLabelEn = obj["displayLabelEn"].get<std::string>();
    preset.displayLabelVi = obj["displayLabelVi"].get<std::string>();

    for (const auto& el : obj["mirroredBaseClassNumbers"])
    {
        if (!el.is_number_integer())
            return std::nullopt;
        preset.mirroredBaseClassNumbers.push_back(el.get<int>());
    }
    for (const auto& el : obj["availableOnRealms"])
    {
        if (!el.is_string())
            return std::nullopt;
        preset.availableOnRealms.push_back(el.get<std::string>());
    }
    for (const auto& el : obj["skillRotationSlots"])
    {
        auto slot = ParseSkillSlotJson(el);
        if (!slot)
            return std::nullopt;
        preset.skillRotationSlots.push_back(*slot);
    }
    for (const auto& el : obj["buffRefreshThresholds"])
    {
        auto buff = ParseBuffSlotJson(el);
        if (!buff)
            return std::nullopt;
        preset.buffRefreshThresholds.push_back(*buff);
    }

    preset.healPotionThresholdPercent = obj["healPotionThresholdPercent"].get<int>();
    preset.manaPotionThresholdPercent = obj["manaPotionThresholdPercent"].get<int>();
    preset.sdPotionThresholdPercent = obj["sdPotionThresholdPercent"].get<int>();
    preset.healSkillThresholdPercent = obj["healSkillThresholdPercent"].get<int>();
    preset.partyHealThresholdPercent = obj["partyHealThresholdPercent"].get<int>();
    preset.rangeTiles = obj["rangeTiles"].get<int>();
    preset.fallbackBasicAttack = obj["fallbackBasicAttack"].get<bool>();
    preset.useCombo = obj["useCombo"].get<bool>();
    preset.retreatHpPercent = obj["retreatHpPercent"].get<int>();
    return preset;
}

std::optional<SmartLootFilterConfig> ParseSmartLootFilterJson(const json& obj)
{
    if (!obj.is_object())
        return std::nullopt;

    static constexpr const char* kRequired[] = {
        "categories",
        "minItemLevel",
        "minExcellentOptions",
        "minFreeSlotsReserve",
        "neverDropProtectedItems",
        "obtainRangeTiles",
        "prioritizeRareDrops",
        "autoDepositJewels",
        "customIncludeKeywords",
        "customExcludeKeywords",
    };
    for (const char* key : kRequired)
    {
        if (!obj.contains(key))
            return std::nullopt;
    }

    const auto& cats = obj["categories"];
    if (!cats.is_object())
        return std::nullopt;

    SmartLootFilterConfig filter;
    for (const LootCategory cat : AllLootCategories())
    {
        const std::string key(FormatLootCategory(cat));
        if (!cats.contains(key) || !cats[key].is_string())
            return std::nullopt;
        const auto action = ParseLootAction(cats[key].get<std::string>());
        if (!action)
            return std::nullopt;
        SetSmartLootCategoryAction(filter.categories, cat, *action);
    }

    if (!obj["minItemLevel"].is_number_integer() || !obj["minExcellentOptions"].is_number_integer() ||
        !obj["minFreeSlotsReserve"].is_number_integer() || !obj["neverDropProtectedItems"].is_boolean() ||
        !obj["obtainRangeTiles"].is_number_integer() || !obj["prioritizeRareDrops"].is_boolean() ||
        !obj["autoDepositJewels"].is_boolean() || !obj["customIncludeKeywords"].is_array() ||
        !obj["customExcludeKeywords"].is_array())
    {
        return std::nullopt;
    }

    filter.minItemLevel = obj["minItemLevel"].get<int>();
    filter.minExcellentOptions = obj["minExcellentOptions"].get<int>();
    filter.minFreeSlotsReserve = obj["minFreeSlotsReserve"].get<int>();
    filter.neverDropProtectedItems = obj["neverDropProtectedItems"].get<bool>();
    filter.obtainRangeTiles = obj["obtainRangeTiles"].get<int>();
    filter.prioritizeRareDrops = obj["prioritizeRareDrops"].get<bool>();
    filter.autoDepositJewels = obj["autoDepositJewels"].get<bool>();

    for (const auto& kw : obj["customIncludeKeywords"])
    {
        if (!kw.is_string())
            return std::nullopt;
        filter.customIncludeKeywords.push_back(kw.get<std::string>());
    }
    for (const auto& kw : obj["customExcludeKeywords"])
    {
        if (!kw.is_string())
            return std::nullopt;
        filter.customExcludeKeywords.push_back(kw.get<std::string>());
    }
    return filter;
}

bool ContainsClassicRealm(const std::vector<std::string>& realms)
{
    return std::any_of(realms.begin(), realms.end(), [](const std::string& r) { return r == "classic"; });
}

bool IsClassicRealmOrTier(const AutoPlayHostPolicy& policy)
{
    return policy.realmKey == "classic" || policy.tierMode == AutoPlayTierMode::Classic;
}
} // namespace

std::optional<AutoPlayTierMode> ParseAutoPlayTierMode(std::string_view text)
{
    if (text == "Classic")
        return AutoPlayTierMode::Classic;
    if (text == "Standard")
        return AutoPlayTierMode::Standard;
    if (text == "Ultimate")
        return AutoPlayTierMode::Ultimate;
    return std::nullopt;
}

std::string_view FormatAutoPlayTierMode(AutoPlayTierMode mode)
{
    switch (mode)
    {
    case AutoPlayTierMode::Classic:
        return "Classic";
    case AutoPlayTierMode::Standard:
        return "Standard";
    case AutoPlayTierMode::Ultimate:
        return "Ultimate";
    }
    return "Classic";
}

std::optional<AutoPlayClassCode> ParseAutoPlayClassCode(std::string_view text)
{
    if (text == "DW")
        return AutoPlayClassCode::DW;
    if (text == "DK")
        return AutoPlayClassCode::DK;
    if (text == "ELF")
        return AutoPlayClassCode::ELF;
    if (text == "MG")
        return AutoPlayClassCode::MG;
    if (text == "DL")
        return AutoPlayClassCode::DL;
    if (text == "SUM")
        return AutoPlayClassCode::SUM;
    if (text == "RF")
        return AutoPlayClassCode::RF;
    return std::nullopt;
}

std::string_view FormatAutoPlayClassCode(AutoPlayClassCode code)
{
    switch (code)
    {
    case AutoPlayClassCode::DW:
        return "DW";
    case AutoPlayClassCode::DK:
        return "DK";
    case AutoPlayClassCode::ELF:
        return "ELF";
    case AutoPlayClassCode::MG:
        return "MG";
    case AutoPlayClassCode::DL:
        return "DL";
    case AutoPlayClassCode::SUM:
        return "SUM";
    case AutoPlayClassCode::RF:
        return "RF";
    }
    return "DW";
}

std::optional<LootCategory> ParseLootCategory(std::string_view text)
{
    if (text == "zen")
        return LootCategory::Zen;
    if (text == "jewels")
        return LootCategory::Jewels;
    if (text == "excellent")
        return LootCategory::Excellent;
    if (text == "ancient")
        return LootCategory::Ancient;
    if (text == "socket")
        return LootCategory::Socket;
    if (text == "quest")
        return LootCategory::Quest;
    if (text == "event")
        return LootCategory::Event;
    if (text == "consumables")
        return LootCategory::Consumables;
    return std::nullopt;
}

std::string_view FormatLootCategory(LootCategory category)
{
    switch (category)
    {
    case LootCategory::Zen:
        return "zen";
    case LootCategory::Jewels:
        return "jewels";
    case LootCategory::Excellent:
        return "excellent";
    case LootCategory::Ancient:
        return "ancient";
    case LootCategory::Socket:
        return "socket";
    case LootCategory::Quest:
        return "quest";
    case LootCategory::Event:
        return "event";
    case LootCategory::Consumables:
        return "consumables";
    }
    return "consumables";
}

LocalizedText GetLootCategoryLabel(LootCategory category)
{
    switch (category)
    {
    case LootCategory::Zen:
        return {"Zen", "Zen"};
    case LootCategory::Jewels:
        return {"Jewels", "Ngọc"};
    case LootCategory::Excellent:
        return {"Excellent Items", "Đồ Hoàn Hảo"};
    case LootCategory::Ancient:
        return {"Ancient Items", "Đồ Thần"};
    case LootCategory::Socket:
        return {"Socket Items", "Đồ Socket"};
    case LootCategory::Quest:
        return {"Quest Items", "Vật phẩm Nhiệm vụ"};
    case LootCategory::Event:
        return {"Event Items", "Vật phẩm Sự kiện"};
    case LootCategory::Consumables:
        return {"Consumables", "Bình hồi phục"};
    }
    return {"Consumables", "Bình hồi phục"};
}

std::array<AutoPlayClassCode, kAutoPlayClassCount> AllAutoPlayClassCodes()
{
    return {
        AutoPlayClassCode::DW,
        AutoPlayClassCode::DK,
        AutoPlayClassCode::ELF,
        AutoPlayClassCode::MG,
        AutoPlayClassCode::DL,
        AutoPlayClassCode::SUM,
        AutoPlayClassCode::RF,
    };
}

std::array<LootCategory, kSmartLootCategoryCount> AllLootCategories()
{
    return {
        LootCategory::Zen,
        LootCategory::Jewels,
        LootCategory::Excellent,
        LootCategory::Ancient,
        LootCategory::Socket,
        LootCategory::Quest,
        LootCategory::Event,
        LootCategory::Consumables,
    };
}

AutoPlayClassPreset DefaultClassPreset(AutoPlayClassCode code)
{
    AutoPlayClassPreset preset;
    preset.classCode = code;
    preset.availableOnRealms = {"s6", "s9", "arena"};
    preset.fallbackBasicAttack = true;

    AutoPlaySkillSlot primary;
    primary.slotIndex = 0;
    primary.role = SkillSlotRole::Primary;
    primary.skillId = 0;
    primary.intervalSeconds = 0;
    primary.condition = SkillSlotCondition::Always;
    primary.conditionValue = 0;

    AutoPlaySkillSlot aoe;
    aoe.slotIndex = 1;
    aoe.role = SkillSlotRole::Aoe;
    aoe.skillId = 0;
    aoe.intervalSeconds = 2;
    aoe.condition = SkillSlotCondition::NearbyHostilesGt1;
    aoe.conditionValue = 2;

    AutoPlayBuffSlot primaryBuff;
    primaryBuff.slotIndex = 0;
    primaryBuff.skillId = 0;
    primaryBuff.refreshRemainingSeconds = 5;
    primaryBuff.castForParty = false;
    primaryBuff.minIntervalSeconds = 10;

    switch (code)
    {
    case AutoPlayClassCode::DW:
        preset.displayLabelEn = "Arcane Mage";
        preset.displayLabelVi = "Pháp Sư";
        preset.mirroredBaseClassNumbers = {0, 2, 3};
        preset.rangeTiles = 6;
        preset.healPotionThresholdPercent = 65;
        preset.manaPotionThresholdPercent = 45;
        preset.sdPotionThresholdPercent = 30;
        preset.healSkillThresholdPercent = 0;
        preset.partyHealThresholdPercent = 0;
        preset.useCombo = false;
        preset.retreatHpPercent = 35;
        preset.skillRotationSlots = {primary, aoe};
        preset.buffRefreshThresholds = {primaryBuff};
        break;
    case AutoPlayClassCode::DK:
        preset.displayLabelEn = "Vanguard Knight";
        preset.displayLabelVi = "Hiệp Sĩ";
        preset.mirroredBaseClassNumbers = {4, 6, 7};
        preset.rangeTiles = 3;
        preset.healPotionThresholdPercent = 70;
        preset.manaPotionThresholdPercent = 35;
        preset.sdPotionThresholdPercent = 35;
        preset.healSkillThresholdPercent = 0;
        preset.partyHealThresholdPercent = 0;
        preset.useCombo = true;
        preset.retreatHpPercent = 25;
        aoe.role = SkillSlotRole::Combo;
        preset.skillRotationSlots = {primary, aoe};
        primaryBuff.castForParty = true;
        preset.buffRefreshThresholds = {primaryBuff};
        break;
    case AutoPlayClassCode::ELF:
        preset.displayLabelEn = "Ranger Archer";
        preset.displayLabelVi = "Cung Thủ";
        preset.mirroredBaseClassNumbers = {8, 10, 11};
        preset.rangeTiles = 6;
        preset.healPotionThresholdPercent = 65;
        preset.manaPotionThresholdPercent = 40;
        preset.sdPotionThresholdPercent = 25;
        preset.healSkillThresholdPercent = 60;
        preset.partyHealThresholdPercent = 60;
        preset.useCombo = false;
        preset.retreatHpPercent = 35;
        preset.skillRotationSlots = {primary, aoe};
        primaryBuff.castForParty = true;
        preset.buffRefreshThresholds = {primaryBuff};
        break;
    case AutoPlayClassCode::MG:
        preset.displayLabelEn = "Spell Blade";
        preset.displayLabelVi = "Đấu Sĩ Phép";
        preset.mirroredBaseClassNumbers = {12, 13};
        preset.rangeTiles = 5;
        preset.healPotionThresholdPercent = 65;
        preset.manaPotionThresholdPercent = 40;
        preset.sdPotionThresholdPercent = 30;
        preset.healSkillThresholdPercent = 0;
        preset.partyHealThresholdPercent = 0;
        preset.useCombo = false;
        preset.retreatHpPercent = 30;
        preset.skillRotationSlots = {primary, aoe};
        break;
    case AutoPlayClassCode::DL:
        preset.displayLabelEn = "Command Lord";
        preset.displayLabelVi = "Thống Lĩnh";
        preset.mirroredBaseClassNumbers = {16, 17};
        preset.rangeTiles = 5;
        preset.healPotionThresholdPercent = 65;
        preset.manaPotionThresholdPercent = 40;
        preset.sdPotionThresholdPercent = 30;
        preset.healSkillThresholdPercent = 0;
        preset.partyHealThresholdPercent = 0;
        preset.useCombo = false;
        preset.retreatHpPercent = 30;
        preset.skillRotationSlots = {primary, aoe};
        primaryBuff.castForParty = true;
        preset.buffRefreshThresholds = {primaryBuff};
        break;
    case AutoPlayClassCode::SUM:
        preset.displayLabelEn = "Hex Summoner";
        preset.displayLabelVi = "Triệu Hồi Sư";
        preset.mirroredBaseClassNumbers = {20, 22, 23};
        preset.rangeTiles = 6;
        preset.healPotionThresholdPercent = 65;
        preset.manaPotionThresholdPercent = 45;
        preset.sdPotionThresholdPercent = 30;
        preset.healSkillThresholdPercent = 55;
        preset.partyHealThresholdPercent = 0;
        preset.useCombo = false;
        preset.retreatHpPercent = 35;
        aoe.role = SkillSlotRole::Debuff;
        preset.skillRotationSlots = {primary, aoe};
        preset.buffRefreshThresholds = {primaryBuff};
        break;
    case AutoPlayClassCode::RF:
        preset.displayLabelEn = "Martial Fighter";
        preset.displayLabelVi = "Võ Sĩ";
        preset.mirroredBaseClassNumbers = {24, 25};
        preset.rangeTiles = 3;
        preset.healPotionThresholdPercent = 70;
        preset.manaPotionThresholdPercent = 35;
        preset.sdPotionThresholdPercent = 35;
        preset.healSkillThresholdPercent = 0;
        preset.partyHealThresholdPercent = 0;
        preset.useCombo = false;
        preset.retreatHpPercent = 25;
        preset.skillRotationSlots = {primary, aoe};
        preset.buffRefreshThresholds = {primaryBuff};
        break;
    }

    return preset;
}

std::array<AutoPlayClassPreset, kAutoPlayClassCount> DefaultClassPresets()
{
    return {
        DefaultClassPreset(AutoPlayClassCode::DW),
        DefaultClassPreset(AutoPlayClassCode::DK),
        DefaultClassPreset(AutoPlayClassCode::ELF),
        DefaultClassPreset(AutoPlayClassCode::MG),
        DefaultClassPreset(AutoPlayClassCode::DL),
        DefaultClassPreset(AutoPlayClassCode::SUM),
        DefaultClassPreset(AutoPlayClassCode::RF),
    };
}

std::optional<AutoPlayClassCode> ClassCodeFromCharacterClassNumber(int classNumber)
{
    for (const AutoPlayClassCode code : AllAutoPlayClassCodes())
    {
        const auto preset = DefaultClassPreset(code);
        if (std::find(preset.mirroredBaseClassNumbers.begin(), preset.mirroredBaseClassNumbers.end(), classNumber) !=
            preset.mirroredBaseClassNumbers.end())
        {
            return code;
        }
    }
    return std::nullopt;
}

bool IsClassAllowedOnRealm(AutoPlayClassCode code, std::string_view realmKey)
{
    if (realmKey == "classic")
    {
        // Classic 0.97d characters support DW, DK, ELF, MG only (though AutoPlay itself stays locked OFF).
        return code == AutoPlayClassCode::DW || code == AutoPlayClassCode::DK || code == AutoPlayClassCode::ELF ||
               code == AutoPlayClassCode::MG;
    }
    return true;
}

AutoPlayHostPolicy DefaultAutoPlayHostPolicy(std::string_view realmKey, AutoPlayTierMode tierMode, bool enabled)
{
    AutoPlayHostPolicy policy;
    policy.schemaVersion = 1;
    policy.realmKey = IsValidRealmSlug(realmKey) ? std::string(realmKey) : "s6";
    policy.tierMode = (policy.realmKey == "classic") ? AutoPlayTierMode::Classic : tierMode;
    policy.enabled = (IsClassicRealmOrTier(policy)) ? false : enabled;
    policy.classicAutoPlayLockedOff = true;
    policy.unifiedSingleWindow = true;
    policy.paidLockActive = false;
    policy.enforceFeatureGates = false;
    policy.hostLimits.allowedRealms = {"s6", "s9", "arena"};
    policy.classPresets = DefaultClassPresets();
    policy.offAttack.enabled = false;
    policy.smartLootFilter.neverDropProtectedItems = true;
    return policy;
}

AutoPlayPolicyValidationResult ValidateAutoPlayHostPolicy(const AutoPlayHostPolicy& policy)
{
    if (policy.schemaVersion != 1)
        return Fail("invalid_schema_version", "AutoPlay policy schemaVersion must equal 1.",
                    "Phiên bản schema chính sách AutoPlay phải bằng 1.");

    if (!IsValidRealmSlug(policy.realmKey))
        return Fail("invalid_realm_key", "Invalid realmKey slug.", "Mã máy chủ realmKey không hợp lệ.");

    if (!policy.classicAutoPlayLockedOff)
        return Fail("classic_lock_flag_disabled", "classicAutoPlayLockedOff invariant must remain true.",
                    "Khóa Classic AutoPlay bắt buộc phải giữ giá trị bật.");

    if (!policy.unifiedSingleWindow)
        return Fail("unified_window_disabled", "unifiedSingleWindow must remain true (#1426).",
                    "Cửa sổ AutoPlay hợp nhất bắt buộc phải được bật.");

    if (policy.paidLockActive || policy.enforceFeatureGates)
        return Fail("paid_lock_forbidden", "Paid feature locks must remain inactive while enforceFeatureGates is false.",
                    "Khóa tính năng trả phí không được bật trong bản 1.1.");

    if (policy.realmKey == "classic" && policy.tierMode != AutoPlayTierMode::Classic)
        return Fail("classic_tier_required", "Classic 0.97d realm must use Classic tierMode.",
                    "Máy chủ Classic 0.97d bắt buộc dùng chế độ Classic.");

    if (IsClassicRealmOrTier(policy) && (policy.enabled || policy.offAttack.enabled))
        return Fail("classic_autoplay_locked_off",
                    "Classic 0.97d AutoPlay and Off-Attack are permanently locked OFF.",
                    "Classic 0.97d khóa vĩnh viễn AutoPlay và Tự đánh ngoại tuyến.");

    if (policy.enabled && ContainsClassicRealm(policy.hostLimits.allowedRealms))
        return Fail("classic_in_allowed_realms", "allowedRealms must never include 'classic' when enabled is true.",
                    "Danh sách realm cho phép không được chứa 'classic' khi bật AutoPlay.");

    const auto& lim = policy.hostLimits;
    if (lim.minLevel < 1 || lim.minLevel > 400 || lim.maxLevel < 1 || lim.maxLevel > 400 ||
        lim.minLevel > lim.maxLevel)
    {
        return Fail("invalid_level_bounds", "AutoPlay minLevel/maxLevel bounds are invalid.",
                    "Giới hạn cấp độ AutoPlay không hợp lệ.");
    }
    if (lim.zenCostPerInterval < 0 || lim.zenCostPerInterval > 100000000 || lim.chargeIntervalMinutes < 1 ||
        lim.chargeIntervalMinutes > 60 || lim.maxHuntingRangeTiles < 1 || lim.maxHuntingRangeTiles > 8 ||
        lim.maxObtainRangeTiles < 1 || lim.maxObtainRangeTiles > 8 || !lim.enforceServerSideSanitization)
    {
        return Fail("invalid_host_limits", "Invalid AutoPlay host limits.",
                    "Giới hạn máy chủ AutoPlay không hợp lệ.");
    }
    if (lim.allowedRealms.size() > 32 || HasDuplicates(lim.allowedRealms) ||
        std::any_of(lim.allowedRealms.begin(), lim.allowedRealms.end(),
                    [](const std::string& r) { return !IsValidRealmSlug(r); }))
    {
        return Fail("invalid_allowed_realms", "Invalid allowedRealms entries.",
                    "Danh sách máy chủ cho phép không hợp lệ.");
    }
    if (lim.allowedMapIds.size() > 128 || HasDuplicates(lim.allowedMapIds) || lim.blockedMapIds.size() > 128 ||
        HasDuplicates(lim.blockedMapIds))
    {
        return Fail("invalid_map_lists", "Duplicate or oversized AutoPlay map lists.",
                    "Danh sách bản đồ AutoPlay trùng lặp hoặc vượt quá giới hạn.");
    }
    for (int id : lim.allowedMapIds)
    {
        if (id < 0 || id > 255)
            return Fail("invalid_map_id", "Map ID out of [0, 255].", "Mã bản đồ nằm ngoài [0, 255].");
    }
    for (int id : lim.blockedMapIds)
    {
        if (id < 0 || id > 255)
            return Fail("invalid_map_id", "Map ID out of [0, 255].", "Mã bản đồ nằm ngoài [0, 255].");
    }

    const auto expectedCodes = AllAutoPlayClassCodes();
    for (std::size_t i = 0; i < kAutoPlayClassCount; ++i)
    {
        const auto& preset = policy.classPresets[i];
        if (preset.classCode != expectedCodes[i])
            return Fail("class_preset_order_mismatch", "Missing or misordered class preset.",
                        "Thiếu hoặc sai thứ tự cấu hình lớp nhân vật.");
        if (!IsValidEnglishLabel(preset.displayLabelEn) || preset.displayLabelVi.size() < 2 ||
            preset.displayLabelVi.size() > 64 || HasDisallowedLink(preset.displayLabelEn) ||
            HasDisallowedLink(preset.displayLabelVi))
        {
            return Fail("invalid_class_preset_labels", "Invalid EN/VI class preset label.",
                        "Nhãn EN/VI của lớp nhân vật không hợp lệ.");
        }
        if (preset.mirroredBaseClassNumbers.empty() || preset.mirroredBaseClassNumbers.size() > 4 ||
            HasDuplicates(preset.mirroredBaseClassNumbers) ||
            std::any_of(preset.mirroredBaseClassNumbers.begin(), preset.mirroredBaseClassNumbers.end(),
                        [](int c) { return c < 0 || c > 63; }))
        {
            return Fail("invalid_class_numbers", "Invalid mirroredBaseClassNumbers.",
                        "Mã lớp nhân vật phản chiếu không hợp lệ.");
        }
        if (preset.availableOnRealms.empty() || preset.availableOnRealms.size() > 32 ||
            HasDuplicates(preset.availableOnRealms) ||
            std::any_of(preset.availableOnRealms.begin(), preset.availableOnRealms.end(),
                        [](const std::string& r) { return !IsValidRealmSlug(r); }))
        {
            return Fail("invalid_preset_realms", "Invalid availableOnRealms on class preset.",
                        "Danh sách realm của lớp nhân vật không hợp lệ.");
        }
        if (preset.skillRotationSlots.empty() || preset.skillRotationSlots.size() > 4 ||
            preset.buffRefreshThresholds.size() > 4)
        {
            return Fail("invalid_slot_count", "Skill/buff slot count out of schema range.",
                        "Số ô kỹ năng hoặc hỗ trợ vượt quá giới hạn.");
        }
        for (const auto& s : preset.skillRotationSlots)
        {
            if (s.slotIndex < 0 || s.slotIndex > 3 || s.skillId < 0 || s.skillId > 65535 || s.intervalSeconds < 0 ||
                s.intervalSeconds > 999 || s.conditionValue < 0 || s.conditionValue > 100)
            {
                return Fail("invalid_skill_slot", "Skill rotation slot out of range.",
                            "Thông số ô kỹ năng nằm ngoài giới hạn.");
            }
        }
        for (const auto& b : preset.buffRefreshThresholds)
        {
            if (b.slotIndex < 0 || b.slotIndex > 3 || b.skillId < 0 || b.skillId > 65535 ||
                b.refreshRemainingSeconds < 0 || b.refreshRemainingSeconds > 120 || b.minIntervalSeconds < 0 ||
                b.minIntervalSeconds > 999)
            {
                return Fail("invalid_buff_slot", "Buff slot out of range.",
                            "Thông số ô hỗ trợ nằm ngoài giới hạn.");
            }
        }
        if (preset.healPotionThresholdPercent < 0 || preset.healPotionThresholdPercent > 99 ||
            preset.manaPotionThresholdPercent < 0 || preset.manaPotionThresholdPercent > 99 ||
            preset.sdPotionThresholdPercent < 0 || preset.sdPotionThresholdPercent > 99 ||
            preset.healSkillThresholdPercent < 0 || preset.healSkillThresholdPercent > 99 ||
            preset.partyHealThresholdPercent < 0 || preset.partyHealThresholdPercent > 99 ||
            preset.rangeTiles < 1 || preset.rangeTiles > 8 || preset.retreatHpPercent < 0 ||
            preset.retreatHpPercent > 90)
        {
            return Fail("invalid_preset_thresholds", "Class preset threshold out of range.",
                        "Ngưỡng hồi phục hoặc phạm vi của lớp nhân vật không hợp lệ.");
        }
    }

    const auto& off = policy.offAttack;
    if (off.maxContinuousHours < 1 || off.maxContinuousHours > 24 || off.dailyMaxHours < 1 || off.dailyMaxHours > 24 ||
        off.requireMinimumFreeBagSlots < 0 || off.requireMinimumFreeBagSlots > 32 ||
        off.maxOfflineAccountsPerAddressHash < 1 || off.maxOfflineAccountsPerAddressHash > 10 ||
        off.allowedMapIds.size() > 128 || HasDuplicates(off.allowedMapIds) || off.blockedMapIds.size() > 128 ||
        HasDuplicates(off.blockedMapIds))
    {
        return Fail("invalid_off_attack", "Off-Attack limits are out of valid bounds.",
                    "Giới hạn Tự đánh ngoại tuyến không hợp lệ.");
    }

    const auto& loot = policy.smartLootFilter;
    if (!loot.neverDropProtectedItems)
        return Fail("protected_drop_guard_disabled", "neverDropProtectedItems safety rule must remain true.",
                    "Quy tắc bảo vệ không làm rơi vật phẩm quý bắt buộc phải bật.");

    if (loot.minItemLevel < 0 || loot.minItemLevel > 15 || loot.minExcellentOptions < 0 ||
        loot.minExcellentOptions > 6 || loot.minFreeSlotsReserve < 0 || loot.minFreeSlotsReserve > 32 ||
        loot.obtainRangeTiles < 1 || loot.obtainRangeTiles > 8)
    {
        return Fail("invalid_smart_loot", "Smart Loot Filter numeric threshold out of range.",
                    "Ngưỡng Bộ lọc Nhặt Thông minh nằm ngoài giới hạn.");
    }

    if (loot.customIncludeKeywords.size() > 32 || HasDuplicates(loot.customIncludeKeywords) ||
        loot.customExcludeKeywords.size() > 32 || HasDuplicates(loot.customExcludeKeywords) ||
        std::any_of(loot.customIncludeKeywords.begin(), loot.customIncludeKeywords.end(),
                    [](const std::string& kw) { return !IsValidLootKeyword(kw); }) ||
        std::any_of(loot.customExcludeKeywords.begin(), loot.customExcludeKeywords.end(),
                    [](const std::string& kw) { return !IsValidLootKeyword(kw); }))
    {
        return Fail("invalid_loot_keywords", "Smart Loot Filter custom keyword invalid.",
                    "Từ khóa tùy chỉnh trong Bộ lọc Nhặt không hợp lệ.");
    }

    if (policy.revision < 0)
        return Fail("invalid_revision", "Revision must be non-negative.", "Số phiên bản phải không âm.");

    if (policy.updatedBy.has_value() && !IsValidUpdatedBy(*policy.updatedBy))
        return Fail("invalid_updated_by", "updatedBy format invalid.", "Trường updatedBy không hợp lệ.");

    return {true, "ok", "AutoPlay policy valid.", "Chính sách AutoPlay hợp lệ."};
}

std::optional<AutoPlayHostPolicy> ParseAutoPlayHostPolicyJson(std::string_view jsonText,
                                                              AutoPlayPolicyValidationResult* outResult)
{
    auto setErr = [&](AutoPlayPolicyValidationResult err) {
        if (outResult != nullptr)
            *outResult = std::move(err);
    };

    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        setErr(Fail("json_parse_error", "Malformed AutoPlay policy JSON.", "Dữ liệu JSON chính sách AutoPlay lỗi."));
        return std::nullopt;
    }

    static constexpr const char* kTopRequired[] = {
        "schemaVersion",
        "realmKey",
        "tierMode",
        "enabled",
        "classicAutoPlayLockedOff",
        "unifiedSingleWindow",
        "paidLockActive",
        "enforceFeatureGates",
        "hostLimits",
        "featureAccess",
        "classPresets",
        "offAttack",
        "smartLootFilter",
        "revision",
        "updatedAt",
        "updatedBy",
    };
    for (const char* key : kTopRequired)
    {
        if (!parsed.contains(key))
        {
            setErr(Fail("missing_required_field", "Missing required top-level field.",
                        "Thiếu trường bắt buộc trong chính sách AutoPlay."));
            return std::nullopt;
        }
    }

    if (!parsed["schemaVersion"].is_number_integer() || !parsed["realmKey"].is_string() ||
        !parsed["tierMode"].is_string() || !parsed["enabled"].is_boolean() ||
        !parsed["classicAutoPlayLockedOff"].is_boolean() || !parsed["unifiedSingleWindow"].is_boolean() ||
        !parsed["paidLockActive"].is_boolean() || !parsed["enforceFeatureGates"].is_boolean() ||
        !parsed["revision"].is_number_integer())
    {
        setErr(Fail("invalid_field_types", "Invalid top-level field types.", "Kiểu dữ liệu chính sách không hợp lệ."));
        return std::nullopt;
    }

    const auto tier = ParseAutoPlayTierMode(parsed["tierMode"].get<std::string>());
    if (!tier)
    {
        setErr(Fail("invalid_tier_mode", "Unknown tierMode.", "Chế độ tierMode không hợp lệ."));
        return std::nullopt;
    }

    AutoPlayHostPolicy policy;
    policy.schemaVersion = parsed["schemaVersion"].get<int>();
    policy.realmKey = parsed["realmKey"].get<std::string>();
    policy.tierMode = *tier;
    policy.enabled = parsed["enabled"].get<bool>();
    policy.classicAutoPlayLockedOff = parsed["classicAutoPlayLockedOff"].get<bool>();
    policy.unifiedSingleWindow = parsed["unifiedSingleWindow"].get<bool>();
    policy.paidLockActive = parsed["paidLockActive"].get<bool>();
    policy.enforceFeatureGates = parsed["enforceFeatureGates"].get<bool>();
    policy.revision = parsed["revision"].get<std::int64_t>();

    if (parsed["updatedAt"].is_string())
        policy.updatedAt = parsed["updatedAt"].get<std::string>();
    else if (!parsed["updatedAt"].is_null())
    {
        setErr(Fail("invalid_updated_at", "updatedAt must be string or null.", "Trường updatedAt không hợp lệ."));
        return std::nullopt;
    }

    if (parsed["updatedBy"].is_string())
        policy.updatedBy = parsed["updatedBy"].get<std::string>();
    else if (!parsed["updatedBy"].is_null())
    {
        setErr(Fail("invalid_updated_by", "updatedBy must be string or null.", "Trường updatedBy không hợp lệ."));
        return std::nullopt;
    }

    const auto& hl = parsed["hostLimits"];
    if (!hl.is_object() || !hl.contains("minLevel") || !hl.contains("maxLevel") ||
        !hl.contains("zenCostPerInterval") || !hl.contains("chargeIntervalMinutes") ||
        !hl.contains("vipTierAllowed") || !hl.contains("allowedRealms") || !hl.contains("allowedMapIds") ||
        !hl.contains("blockedMapIds") || !hl.contains("maxHuntingRangeTiles") ||
        !hl.contains("maxObtainRangeTiles") || !hl.contains("enforceServerSideSanitization"))
    {
        setErr(Fail("invalid_host_limits", "Incomplete hostLimits object.", "Thiếu thông số hostLimits."));
        return std::nullopt;
    }
    if (!hl["minLevel"].is_number_integer() || !hl["maxLevel"].is_number_integer() ||
        !hl["zenCostPerInterval"].is_number_integer() || !hl["chargeIntervalMinutes"].is_number_integer() ||
        !hl["vipTierAllowed"].is_string() || !hl["allowedRealms"].is_array() || !hl["allowedMapIds"].is_array() ||
        !hl["blockedMapIds"].is_array() || !hl["maxHuntingRangeTiles"].is_number_integer() ||
        !hl["maxObtainRangeTiles"].is_number_integer() || !hl["enforceServerSideSanitization"].is_boolean())
    {
        setErr(Fail("invalid_host_limits", "Invalid hostLimits field type.", "Kiểu dữ liệu hostLimits sai."));
        return std::nullopt;
    }
    const auto vipAllowed = ParseVipTierAllowed(hl["vipTierAllowed"].get<std::string>());
    if (!vipAllowed)
    {
        setErr(Fail("invalid_vip_tier", "Unknown vipTierAllowed.", "Giá trị vipTierAllowed không hợp lệ."));
        return std::nullopt;
    }

    policy.hostLimits.minLevel = hl["minLevel"].get<int>();
    policy.hostLimits.maxLevel = hl["maxLevel"].get<int>();
    policy.hostLimits.zenCostPerInterval = hl["zenCostPerInterval"].get<int>();
    policy.hostLimits.chargeIntervalMinutes = hl["chargeIntervalMinutes"].get<int>();
    policy.hostLimits.vipTierAllowed = *vipAllowed;
    policy.hostLimits.maxHuntingRangeTiles = hl["maxHuntingRangeTiles"].get<int>();
    policy.hostLimits.maxObtainRangeTiles = hl["maxObtainRangeTiles"].get<int>();
    policy.hostLimits.enforceServerSideSanitization = hl["enforceServerSideSanitization"].get<bool>();

    for (const auto& r : hl["allowedRealms"])
    {
        if (!r.is_string())
        {
            setErr(Fail("invalid_allowed_realms", "Non-string allowedRealms element.", "allowedRealms sai kiểu."));
            return std::nullopt;
        }
        policy.hostLimits.allowedRealms.push_back(r.get<std::string>());
    }
    for (const auto& m : hl["allowedMapIds"])
    {
        if (!m.is_number_integer())
        {
            setErr(Fail("invalid_map_lists", "Non-integer allowedMapIds element.", "allowedMapIds sai kiểu."));
            return std::nullopt;
        }
        policy.hostLimits.allowedMapIds.push_back(m.get<int>());
    }
    for (const auto& m : hl["blockedMapIds"])
    {
        if (!m.is_number_integer())
        {
            setErr(Fail("invalid_map_lists", "Non-integer blockedMapIds element.", "blockedMapIds sai kiểu."));
            return std::nullopt;
        }
        policy.hostLimits.blockedMapIds.push_back(m.get<int>());
    }

    const auto& fa = parsed["featureAccess"];
    if (!fa.is_object())
    {
        setErr(Fail("invalid_feature_access", "featureAccess must be object.", "featureAccess không hợp lệ."));
        return std::nullopt;
    }
    struct FeatureBinding
    {
        const char* key;
        AutoPlayFeatureMode AutoPlayFeatureAccessMatrix::*member;
    };
    static constexpr FeatureBinding kFeatureBindings[] = {
        {"sparkleGuide", &AutoPlayFeatureAccessMatrix::sparkleGuide},
        {"extrasTown", &AutoPlayFeatureAccessMatrix::extrasTown},
        {"manaSdPotions", &AutoPlayFeatureAccessMatrix::manaSdPotions},
        {"jewelDeposit", &AutoPlayFeatureAccessMatrix::jewelDeposit},
        {"targetPriority", &AutoPlayFeatureAccessMatrix::targetPriority},
        {"patrol", &AutoPlayFeatureAccessMatrix::patrol},
        {"survival", &AutoPlayFeatureAccessMatrix::survival},
        {"bossFocus", &AutoPlayFeatureAccessMatrix::bossFocus},
        {"presetsAndStats", &AutoPlayFeatureAccessMatrix::presetsAndStats},
        {"stopTimer", &AutoPlayFeatureAccessMatrix::stopTimer},
        {"alerts", &AutoPlayFeatureAccessMatrix::alerts},
        {"hudBar", &AutoPlayFeatureAccessMatrix::hudBar},
        {"autoPickSkills", &AutoPlayFeatureAccessMatrix::autoPickSkills},
        {"partySupport", &AutoPlayFeatureAccessMatrix::partySupport},
        {"partyHeal", &AutoPlayFeatureAccessMatrix::partyHeal},
        {"autoRepair", &AutoPlayFeatureAccessMatrix::autoRepair},
        {"selfDefense", &AutoPlayFeatureAccessMatrix::selfDefense},
    };
    for (const auto& binding : kFeatureBindings)
    {
        if (!fa.contains(binding.key) || !fa[binding.key].is_string())
        {
            setErr(Fail("invalid_feature_access", "Missing featureAccess flag.", "Thiếu quyền tính năng AutoPlay."));
            return std::nullopt;
        }
        const auto mode = ParseFeatureMode(fa[binding.key].get<std::string>());
        if (!mode)
        {
            setErr(Fail("invalid_feature_access", "Unknown featureAccess mode.", "Chế độ featureAccess không hợp lệ."));
            return std::nullopt;
        }
        policy.featureAccess.*(binding.member) = *mode;
    }

    const auto& cp = parsed["classPresets"];
    if (!cp.is_object())
    {
        setErr(Fail("invalid_class_presets", "classPresets must be object.", "classPresets không hợp lệ."));
        return std::nullopt;
    }
    const auto allCodes = AllAutoPlayClassCodes();
    for (std::size_t i = 0; i < kAutoPlayClassCount; ++i)
    {
        const std::string key(FormatAutoPlayClassCode(allCodes[i]));
        if (!cp.contains(key))
        {
            setErr(Fail("missing_class_preset", "Missing class preset for one of the 7 classes.",
                        "Thiếu cấu hình cho một trong 7 lớp nhân vật."));
            return std::nullopt;
        }
        const auto parsedPreset = ParseClassPresetJson(allCodes[i], cp[key]);
        if (!parsedPreset)
        {
            setErr(Fail("invalid_class_preset", "Malformed class preset object.",
                        "Cấu hình lớp nhân vật không hợp lệ."));
            return std::nullopt;
        }
        policy.classPresets[i] = *parsedPreset;
    }

    const auto& oa = parsed["offAttack"];
    if (!oa.is_object() || !oa.contains("enabled") || !oa.contains("maxContinuousHours") ||
        !oa.contains("dailyMaxHours") || !oa.contains("allowedMapIds") || !oa.contains("blockedMapIds") ||
        !oa.contains("disconnectOnBagFullOrDeath") || !oa.contains("requireMinimumFreeBagSlots") ||
        !oa.contains("maxOfflineAccountsPerAddressHash"))
    {
        setErr(Fail("invalid_off_attack", "Incomplete offAttack object.", "Thiếu thông số offAttack."));
        return std::nullopt;
    }
    if (!oa["enabled"].is_boolean() || !oa["maxContinuousHours"].is_number_integer() ||
        !oa["dailyMaxHours"].is_number_integer() || !oa["allowedMapIds"].is_array() ||
        !oa["blockedMapIds"].is_array() || !oa["disconnectOnBagFullOrDeath"].is_boolean() ||
        !oa["requireMinimumFreeBagSlots"].is_number_integer() ||
        !oa["maxOfflineAccountsPerAddressHash"].is_number_integer())
    {
        setErr(Fail("invalid_off_attack", "Invalid offAttack field type.", "Kiểu dữ liệu offAttack sai."));
        return std::nullopt;
    }
    policy.offAttack.enabled = oa["enabled"].get<bool>();
    policy.offAttack.maxContinuousHours = oa["maxContinuousHours"].get<int>();
    policy.offAttack.dailyMaxHours = oa["dailyMaxHours"].get<int>();
    policy.offAttack.disconnectOnBagFullOrDeath = oa["disconnectOnBagFullOrDeath"].get<bool>();
    policy.offAttack.requireMinimumFreeBagSlots = oa["requireMinimumFreeBagSlots"].get<int>();
    policy.offAttack.maxOfflineAccountsPerAddressHash = oa["maxOfflineAccountsPerAddressHash"].get<int>();
    for (const auto& m : oa["allowedMapIds"])
    {
        if (!m.is_number_integer())
        {
            setErr(Fail("invalid_off_attack", "Non-integer offAttack allowedMapIds.", "allowedMapIds sai kiểu."));
            return std::nullopt;
        }
        policy.offAttack.allowedMapIds.push_back(m.get<int>());
    }
    for (const auto& m : oa["blockedMapIds"])
    {
        if (!m.is_number_integer())
        {
            setErr(Fail("invalid_off_attack", "Non-integer offAttack blockedMapIds.", "blockedMapIds sai kiểu."));
            return std::nullopt;
        }
        policy.offAttack.blockedMapIds.push_back(m.get<int>());
    }

    const auto loot = ParseSmartLootFilterJson(parsed["smartLootFilter"]);
    if (!loot)
    {
        setErr(Fail("invalid_smart_loot", "Invalid smartLootFilter object.", "Cấu hình Bộ lọc Nhặt không hợp lệ."));
        return std::nullopt;
    }
    policy.smartLootFilter = *loot;

    const auto validation = ValidateAutoPlayHostPolicy(policy);
    setErr(validation);
    if (!validation.valid)
        return std::nullopt;
    return policy;
}

AutoPlayHostPolicy EnforceClassicAutoPlayGuard(const AutoPlayHostPolicy& policy)
{
    AutoPlayHostPolicy guarded = policy;
    guarded.classicAutoPlayLockedOff = true;
    guarded.unifiedSingleWindow = true;
    guarded.paidLockActive = false;
    guarded.enforceFeatureGates = false;
    guarded.smartLootFilter.neverDropProtectedItems = true;

    if (IsClassicRealmOrTier(guarded))
    {
        guarded.tierMode = AutoPlayTierMode::Classic;
        guarded.enabled = false;
        guarded.offAttack.enabled = false;
    }

    auto& allowed = guarded.hostLimits.allowedRealms;
    allowed.erase(std::remove(allowed.begin(), allowed.end(), std::string("classic")), allowed.end());
    return guarded;
}

AutoPlayActivationResult EvaluateAutoPlayClientActivation(const AutoPlayHostPolicy& policy,
                                                          int currentMapId,
                                                          int characterLevel,
                                                          int vipLevel,
                                                          int freeBagSlots,
                                                          bool requestOffAttack)
{
    const auto fail = [](std::string_view code, std::string_view en, std::string_view vi, bool visible) {
        return AutoPlayActivationResult{false, visible, false, std::string(code), std::string(en), std::string(vi)};
    };

    const auto validation = ValidateAutoPlayHostPolicy(policy);
    if (!validation.valid)
        return fail(validation.reasonCode, validation.errorEn, validation.errorVi, false);

    if (IsClassicRealmOrTier(policy))
        return fail("classic_autoplay_locked_off",
                    "AutoPlay is permanently disabled on Classic 0.97d.",
                    "AutoPlay bị khóa vĩnh viễn trên máy chủ Classic 0.97d.",
                    false);

    if (!policy.enabled)
        return fail("autoplay_disabled_by_host",
                    "AutoPlay is disabled on this realm.",
                    "AutoPlay hiện đang tắt trên máy chủ này.",
                    false);

    const auto& lim = policy.hostLimits;
    if (!lim.allowedRealms.empty() &&
        std::find(lim.allowedRealms.begin(), lim.allowedRealms.end(), policy.realmKey) == lim.allowedRealms.end())
    {
        return fail("realm_not_allowed",
                    "AutoPlay is not enabled for this realm.",
                    "Máy chủ hiện tại không cho phép sử dụng AutoPlay.",
                    false);
    }

    if (std::find(lim.blockedMapIds.begin(), lim.blockedMapIds.end(), currentMapId) != lim.blockedMapIds.end())
    {
        return fail("map_blocked",
                    "AutoPlay cannot be activated on this map.",
                    "Không thể bật AutoPlay tại bản đồ này.",
                    true);
    }
    if (!lim.allowedMapIds.empty() &&
        std::find(lim.allowedMapIds.begin(), lim.allowedMapIds.end(), currentMapId) == lim.allowedMapIds.end())
    {
        return fail("map_not_allowed",
                    "AutoPlay is restricted on this map.",
                    "Bản đồ này không nằm trong danh sách hỗ trợ AutoPlay.",
                    true);
    }

    if (characterLevel < lim.minLevel || characterLevel > lim.maxLevel)
    {
        return fail("level_out_of_range",
                    "Character level does not meet AutoPlay limits.",
                    "Cấp độ nhân vật chưa đạt yêu cầu bật AutoPlay.",
                    true);
    }

    if ((lim.vipTierAllowed == VipTierAllowed::Vip1Plus && vipLevel < 1) ||
        (lim.vipTierAllowed == VipTierAllowed::Vip2Plus && vipLevel < 2))
    {
        return fail("vip_tier_required",
                    "Higher host membership tier required for AutoPlay.",
                    "Yêu cầu cấp thành viên máy chủ cao hơn để bật AutoPlay.",
                    true);
    }

    bool offAttackOk = false;
    if (requestOffAttack)
    {
        if (!policy.offAttack.enabled)
            return fail("off_attack_disabled",
                        "Off-Attack is disabled by host policy.",
                        "Tự đánh ngoại tuyến hiện đang tắt theo quy định máy chủ.",
                        true);
        if (freeBagSlots < policy.offAttack.requireMinimumFreeBagSlots)
            return fail("insufficient_bag_slots",
                        "Not enough free inventory slots to start Off-Attack.",
                        "Không đủ ô trống hành trang để bật Tự đánh ngoại tuyến.",
                        true);
        if (std::find(policy.offAttack.blockedMapIds.begin(), policy.offAttack.blockedMapIds.end(), currentMapId) !=
            policy.offAttack.blockedMapIds.end())
        {
            return fail("off_attack_map_blocked",
                        "Off-Attack is not permitted on this map.",
                        "Bản đồ này không cho phép Tự đánh ngoại tuyến.",
                        true);
        }
        if (!policy.offAttack.allowedMapIds.empty() &&
            std::find(policy.offAttack.allowedMapIds.begin(), policy.offAttack.allowedMapIds.end(), currentMapId) ==
                policy.offAttack.allowedMapIds.end())
        {
            return fail("off_attack_map_not_allowed",
                        "Off-Attack is restricted to allowed maps.",
                        "Chỉ được phép Tự đánh ngoại tuyến tại các bản đồ quy định.",
                        true);
        }
        offAttackOk = true;
    }

    return {
        true,
        true,
        offAttackOk,
        "allowed",
        "AutoPlay ready.",
        "AutoPlay sẵn sàng hoạt động.",
    };
}

LootAction GetSmartLootCategoryAction(const SmartLootCategories& categories, LootCategory category)
{
    switch (category)
    {
    case LootCategory::Zen:
        return categories.zen;
    case LootCategory::Jewels:
        return categories.jewels;
    case LootCategory::Excellent:
        return categories.excellent;
    case LootCategory::Ancient:
        return categories.ancient;
    case LootCategory::Socket:
        return categories.socket;
    case LootCategory::Quest:
        return categories.quest;
    case LootCategory::Event:
        return categories.event;
    case LootCategory::Consumables:
        return categories.consumables;
    }
    return LootAction::Ignore;
}

void SetSmartLootCategoryAction(SmartLootCategories& categories, LootCategory category, LootAction action)
{
    switch (category)
    {
    case LootCategory::Zen:
        categories.zen = action;
        break;
    case LootCategory::Jewels:
        categories.jewels = action;
        break;
    case LootCategory::Excellent:
        categories.excellent = action;
        break;
    case LootCategory::Ancient:
        categories.ancient = action;
        break;
    case LootCategory::Socket:
        categories.socket = action;
        break;
    case LootCategory::Quest:
        categories.quest = action;
        break;
    case LootCategory::Event:
        categories.event = action;
        break;
    case LootCategory::Consumables:
        categories.consumables = action;
        break;
    }
}

LootPickupDecision EvaluateSmartLootPickup(const SmartLootFilterConfig& filter,
                                           const LootCandidateItem& candidate,
                                           int freeBagSlots)
{
    if (candidate.distanceTiles > filter.obtainRangeTiles)
        return {false, 0, "out_of_obtain_range"};

    for (const auto& kw : filter.customExcludeKeywords)
    {
        if (ContainsCaseInsensitive(candidate.itemName, kw))
            return {false, 0, "excluded_by_keyword"};
    }

    if (candidate.category != LootCategory::Zen && freeBagSlots <= filter.minFreeSlotsReserve)
        return {false, 0, "bag_reserve_threshold"};

    bool customIncluded = false;
    for (const auto& kw : filter.customIncludeKeywords)
    {
        if (ContainsCaseInsensitive(candidate.itemName, kw))
        {
            customIncluded = true;
            break;
        }
    }

    if (!customIncluded)
    {
        if (GetSmartLootCategoryAction(filter.categories, candidate.category) != LootAction::Pick)
            return {false, 0, "category_ignored"};

        if (candidate.category == LootCategory::Excellent &&
            candidate.excellentOptionCount < filter.minExcellentOptions)
        {
            return {false, 0, "excellent_options_below_min"};
        }

        if ((candidate.category == LootCategory::Excellent || candidate.category == LootCategory::Socket ||
             candidate.category == LootCategory::Ancient) &&
            candidate.itemLevel < filter.minItemLevel)
        {
            return {false, 0, "item_level_below_min"};
        }
    }

    int score = 10;
    if (filter.prioritizeRareDrops)
    {
        switch (candidate.category)
        {
        case LootCategory::Ancient:
            score = 100;
            break;
        case LootCategory::Jewels:
            score = 90;
            break;
        case LootCategory::Socket:
            score = 80;
            break;
        case LootCategory::Excellent:
            score = 70;
            break;
        case LootCategory::Quest:
            score = 60;
            break;
        case LootCategory::Event:
            score = 50;
            break;
        case LootCategory::Zen:
            score = 20;
            break;
        case LootCategory::Consumables:
            score = 15;
            break;
        }
    }

    return {true, score, customIncluded ? "picked_custom_include" : "picked_category_match"};
}

bool CanDisposeItemSafely(const SmartLootFilterConfig& filter,
                          const LootCandidateItem& item,
                          std::string* reasonOut)
{
    auto block = [&](std::string_view reason) {
        if (reasonOut != nullptr)
            *reasonOut = std::string(reason);
        return false;
    };

    if (!filter.neverDropProtectedItems)
        return block("safety_invariant_violated");

    if (item.isEquipped)
        return block("protected_equipped_item");
    if (item.isProtected)
        return block("protected_marked_item");
    if (item.isQuestItem || item.category == LootCategory::Quest)
        return block("protected_quest_item");
    if (item.isAncientItem || item.category == LootCategory::Ancient)
        return block("protected_ancient_item");
    if (item.isSocketedItem || item.category == LootCategory::Socket)
        return block("protected_socket_item");

    if (reasonOut != nullptr)
        reasonOut->clear();
    return true;
}
} // namespace GameLogic::Automation
