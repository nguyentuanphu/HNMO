// <copyright file="GearComparisonAndTransmog.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "GameLogic/Items/GearComparisonAndTransmog.h"

#include <algorithm>
#include <cctype>
#include <set>

namespace GameLogic::Items
{
namespace
{
std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    return out;
}

bool ContainsCaseInsensitive(std::string_view haystack, std::string_view needle)
{
    if (needle.empty())
        return true;
    return ToLowerAscii(haystack).find(ToLowerAscii(needle)) != std::string::npos;
}

bool HasControlChars(std::string_view text)
{
    return std::any_of(text.begin(), text.end(), [](unsigned char ch) { return ch < 0x20; });
}

bool HasHtmlTag(std::string_view text)
{
    const auto open = text.find('<');
    if (open == std::string_view::npos)
        return false;
    return text.find('>', open + 1) != std::string_view::npos;
}

bool IsValidRealmSlug(std::string_view s)
{
    if (s.size() < 2 || s.size() > 16)
        return false;
    const unsigned char c0 = static_cast<unsigned char>(s[0]);
    if (c0 < 'a' || c0 > 'z')
        return false;
    return std::all_of(s.begin() + 1, s.end(), [](unsigned char ch) {
        return (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-';
    });
}

UxValidationResult FailUx(std::string_view code, std::string_view en, std::string_view vi)
{
    return {false, std::string(code), std::string(en), std::string(vi)};
}

ItemStatsSnapshot CombineWeaponSlots(const ItemStatsSnapshot& main, const ItemStatsSnapshot& off)
{
    ItemStatsSnapshot combined = main;
    combined.defense += off.defense;
    combined.damageMin += off.damageMin;
    combined.damageMax += off.damageMax;
    combined.attackSpeed = std::max(main.attackSpeed, off.attackSpeed);
    combined.excellentOptionsCount = std::min(6, main.excellentOptionsCount + off.excellentOptionsCount);
    combined.ancientBonus += off.ancientBonus;
    combined.socketCount = std::min(5, main.socketCount + off.socketCount);
    combined.durability += off.durability;
    combined.requiredLevel = std::max(main.requiredLevel, off.requiredLevel);
    combined.requiredStrength = std::max(main.requiredStrength, off.requiredStrength);
    combined.requiredAgility = std::max(main.requiredAgility, off.requiredAgility);
    combined.requiredVitality = std::max(main.requiredVitality, off.requiredVitality);
    combined.requiredEnergy = std::max(main.requiredEnergy, off.requiredEnergy);
    combined.requiredCommand = std::max(main.requiredCommand, off.requiredCommand);
    return combined;
}

GearStatDeltaValues ComputeDeltasFromBaseline(const ComparedAttributesFlags& flags,
                                              const ItemStatsSnapshot& hovered,
                                              const ItemStatsSnapshot& baseline)
{
    GearStatDeltaValues d;
    if (flags.defense)
        d.defense = hovered.defense - baseline.defense;
    if (flags.damageMin)
        d.damageMin = hovered.damageMin - baseline.damageMin;
    if (flags.damageMax)
        d.damageMax = hovered.damageMax - baseline.damageMax;
    if (flags.attackSpeed)
        d.attackSpeed = hovered.attackSpeed - baseline.attackSpeed;
    if (flags.excellentOptionsCount)
        d.excellentOptionsCount = std::clamp(hovered.excellentOptionsCount - baseline.excellentOptionsCount, -6, 6);
    if (flags.ancientBonus)
        d.ancientBonus = hovered.ancientBonus - baseline.ancientBonus;
    if (flags.socketCount)
        d.socketCount = std::clamp(hovered.socketCount - baseline.socketCount, -5, 5);
    if (flags.durability)
        d.durability = hovered.durability - baseline.durability;
    if (flags.requiredLevel)
        d.requiredLevel = std::clamp(hovered.requiredLevel - baseline.requiredLevel, -400, 400);
    if (flags.requiredStrength)
        d.requiredStrength = hovered.requiredStrength - baseline.requiredStrength;
    if (flags.requiredAgility)
        d.requiredAgility = hovered.requiredAgility - baseline.requiredAgility;
    if (flags.requiredVitality)
        d.requiredVitality = hovered.requiredVitality - baseline.requiredVitality;
    if (flags.requiredEnergy)
        d.requiredEnergy = hovered.requiredEnergy - baseline.requiredEnergy;
    if (flags.requiredCommand)
        d.requiredCommand = hovered.requiredCommand - baseline.requiredCommand;
    return d;
}

int ScorePositiveGain(const GearStatDeltaValues& d)
{
    int score = 0;
    auto accumulateHigherBetter = [&](int val) {
        if (val > 0)
            score += 1;
        else if (val < 0)
            score -= 1;
    };
    accumulateHigherBetter(d.defense);
    accumulateHigherBetter(d.damageMin);
    accumulateHigherBetter(d.damageMax);
    accumulateHigherBetter(d.attackSpeed);
    accumulateHigherBetter(d.excellentOptionsCount);
    accumulateHigherBetter(d.ancientBonus);
    accumulateHigherBetter(d.socketCount);
    return score;
}

bool HasAnyDelta(const GearStatDeltaValues& d)
{
    return d.defense != 0 || d.damageMin != 0 || d.damageMax != 0 || d.attackSpeed != 0 ||
           d.excellentOptionsCount != 0 || d.ancientBonus != 0 || d.socketCount != 0 || d.durability != 0 ||
           d.requiredLevel != 0 || d.requiredStrength != 0 || d.requiredAgility != 0 || d.requiredVitality != 0 ||
           d.requiredEnergy != 0 || d.requiredCommand != 0;
}

bool ShouldHideForPvpPolicy(const TransmogWardrobeConfig& config, CombatVenueContext venue)
{
    switch (venue)
    {
    case CombatVenueContext::TownOrPve:
        return false;
    case CombatVenueContext::Duel1v1:
        if (config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInAllPvp ||
            config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInCompetitivePvp)
        {
            return true;
        }
        return config.pvpVisibilityOverrides.duel1v1 == PvpVisibilityOverride::ShowRealGear;
    case CombatVenueContext::FreePk:
        if (config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInAllPvp)
            return true;
        return config.pvpVisibilityOverrides.freePk == PvpVisibilityOverride::ShowRealGear;
    case CombatVenueContext::CastleSiege:
        if (config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInAllPvp ||
            config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInCompetitivePvp ||
            config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInCastleSiege)
        {
            return true;
        }
        return config.pvpVisibilityOverrides.castleSiege == PvpVisibilityOverride::ShowRealGear;
    case CombatVenueContext::CrossHostArena:
        if (config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInAllPvp ||
            config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInCompetitivePvp ||
            config.pvpVisibilityPolicy == PvpVisibilityPolicy::ShowRealGearInCrossHostArena)
        {
            return true;
        }
        return config.pvpVisibilityOverrides.crossHostArena == PvpVisibilityOverride::ShowRealGear;
    }
    return false;
}

bool IsBoxCodeValid(std::string_view boxCode)
{
    if (boxCode.size() < 2 || boxCode.size() > 48)
        return false;
    const unsigned char c0 = static_cast<unsigned char>(boxCode[0]);
    if (!((c0 >= 'a' && c0 <= 'z') || (c0 >= '0' && c0 <= '9')))
        return false;
    return std::all_of(boxCode.begin() + 1, boxCode.end(), [](unsigned char ch) {
        return (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-';
    });
}
bool ContainsBlockedRepoHost(const std::string& lower)
{
    const std::string dotCom = ".com";
    return lower.find(std::string("github") + dotCom) != std::string::npos ||
           lower.find(std::string("githubusercontent") + dotCom) != std::string::npos ||
           lower.find(std::string("gitlab") + dotCom) != std::string::npos;
}
} // namespace

bool IsSafeNoGitHubText(std::string_view text)
{
    if (text.empty() || text.size() > 240 || HasControlChars(text) || HasHtmlTag(text))
        return false;

    const std::string lower = ToLowerAscii(text);
    if (ContainsBlockedRepoHost(lower))
        return false;

    const auto schemePos = lower.find("http");
    if (schemePos != std::string::npos && lower.find("github", schemePos) != std::string::npos)
        return false;

    return true;
}

bool IsSafeFilterQuery(std::string_view text)
{
    if (text.size() > 64 || HasControlChars(text) || HasHtmlTag(text))
        return false;
    const std::string lower = ToLowerAscii(text);
    return !ContainsBlockedRepoHost(lower);
}

UxLocalizedText GetTooltipCompareHeaderCopy()
{
    return {"Comparison vs Equipped", "So sánh với trang bị đang mặc"};
}

UxLocalizedText GetTooltipTwoHandedSwapBadgeCopy()
{
    return {"2H Swap Preview", "Xem trước đổi vũ khí 2 tay"};
}

UxLocalizedText GetDropGuideTitleCopy()
{
    return {"Drop Guide", "Tra cứu tỷ lệ rơi đồ"};
}

UxLocalizedText GetDropGuideLiveNoticeCopy()
{
    return {"Synced live from this server's active drop settings.",
            "Đồng bộ trực tiếp từ cấu hình rơi đồ đang bật của máy chủ."};
}

UxLocalizedText GetDropGuideEmptyCopy()
{
    return {"No active drops match these filters.", "Không có vật phẩm đang hoạt động khớp với bộ lọc."};
}

UxLocalizedText GetTransmogTitleCopy()
{
    return {"Cosmetic Wardrobe", "Tủ ngoại trang"};
}

UxLocalizedText GetTransmogPreservesStatsNoticeCopy()
{
    return {"Visual only - keeps 100% of your real item stats and options.",
            "Chỉ đổi ngoại hình - giữ nguyên 100% chỉ số và dòng của trang bị thật."};
}

UxLocalizedText GetTransmogRevertButtonCopy()
{
    return {"Show Real Look", "Hiện ngoại hình thật"};
}

UxLocalizedText GetTransmogPvpRealGearNoticeCopy()
{
    return {"Real equipped gear is shown in competitive PvP.",
            "Trang bị thật được hiển thị trong chế độ PvP cạnh tranh."};
}

ItemComparisonDeltaResult ComputeGearComparisonDelta(const GearComparisonConfig& config,
                                                      const ItemStatsSnapshot& hoveredItem,
                                                      const std::optional<ItemStatsSnapshot>& equippedPrimary,
                                                      const std::optional<ItemStatsSnapshot>& equippedSecondary,
                                                      const std::optional<HeroStatRequirementsProfile>& heroStats)
{
    ItemComparisonDeltaResult out;
    out.locale = (config.locale == "vi") ? "vi" : "en";
    out.hoveredSlot = hoveredItem.slot;
    out.showDeltaBadges = config.showDeltaBadges;
    out.pureVisualOnly = true;

    const auto hdr = GetTooltipCompareHeaderCopy();
    out.headerLabel = (out.locale == "vi") ? hdr.vi : hdr.en;

    if (config.showRequirementGapWarning && heroStats.has_value())
    {
        out.requirementWarnings.levelUnmet = hoveredItem.requiredLevel > heroStats->level;
        out.requirementWarnings.strengthUnmet = hoveredItem.requiredStrength > heroStats->strength;
        out.requirementWarnings.agilityUnmet = hoveredItem.requiredAgility > heroStats->agility;
        out.requirementWarnings.vitalityUnmet = hoveredItem.requiredVitality > heroStats->vitality;
        out.requirementWarnings.energyUnmet = hoveredItem.requiredEnergy > heroStats->energy;
        out.requirementWarnings.commandUnmet = hoveredItem.requiredCommand > heroStats->command;
    }

    const bool isWeaponCompare =
        hoveredItem.slot == EquipmentSlot::WeaponMain || hoveredItem.slot == EquipmentSlot::WeaponOff;

    std::optional<ItemStatsSnapshot> baseline;
    if (config.swapPreviewForTwoHanded && isWeaponCompare)
    {
        if (hoveredItem.twoHanded && equippedPrimary.has_value() && equippedSecondary.has_value())
        {
            out.equippedSlotsCompared = {equippedPrimary->slot, equippedSecondary->slot};
            out.swapPreviewForTwoHandedApplied = true;
            baseline = CombineWeaponSlots(*equippedPrimary, *equippedSecondary);
        }
        else if (hoveredItem.twoHanded && (equippedPrimary.has_value() || equippedSecondary.has_value()))
        {
            const auto& present = equippedPrimary.has_value() ? *equippedPrimary : *equippedSecondary;
            out.equippedSlotsCompared = {present.slot};
            out.swapPreviewForTwoHandedApplied = present.slot != hoveredItem.slot || equippedSecondary.has_value();
            baseline = present;
        }
        else if (!hoveredItem.twoHanded && equippedPrimary.has_value() && equippedPrimary->twoHanded)
        {
            out.equippedSlotsCompared = {equippedPrimary->slot};
            out.swapPreviewForTwoHandedApplied = true;
            baseline = *equippedPrimary;
        }
        else if (equippedPrimary.has_value())
        {
            out.equippedSlotsCompared = {equippedPrimary->slot};
            baseline = *equippedPrimary;
        }
    }
    else if (equippedPrimary.has_value())
    {
        out.equippedSlotsCompared = {equippedPrimary->slot};
        baseline = *equippedPrimary;
    }

    if (out.swapPreviewForTwoHandedApplied)
    {
        const auto badge = GetTooltipTwoHandedSwapBadgeCopy();
        out.twoHandedSwapBadgeLabel = (out.locale == "vi") ? badge.vi : badge.en;
    }

    if (!baseline.has_value())
    {
        ItemStatsSnapshot zero{};
        out.deltas = ComputeDeltasFromBaseline(config.comparedAttributes, hoveredItem, zero);
        out.overallDirection = ComparisonDirection::EmptySlot;
        return out;
    }

    out.deltas = ComputeDeltasFromBaseline(config.comparedAttributes, hoveredItem, *baseline);
    if (!HasAnyDelta(out.deltas))
    {
        out.overallDirection = ComparisonDirection::Sidegrade;
        return out;
    }

    const int score = ScorePositiveGain(out.deltas);
    if (score > 0)
        out.overallDirection = ComparisonDirection::Upgrade;
    else if (score < 0)
        out.overallDirection = ComparisonDirection::Downgrade;
    else
        out.overallDirection = ComparisonDirection::Sidegrade;

    return out;
}

UxValidationResult ValidateGearComparisonConfig(const GearComparisonConfig& config)
{
    if (!config.pureVisualOnly)
        return FailUx("pure_visual_violated", "Gear comparison must remain pureVisualOnly.",
                      "So sánh trang bị bắt buộc chỉ hiển thị trực quan.");
    if (config.locale != "en" && config.locale != "vi")
        return FailUx("invalid_locale", "Unsupported tooltip locale.", "Ngôn ngữ chú thích không hợp lệ.");
    return {true, "ok", "Gear comparison config valid.", "Cấu hình so sánh trang bị hợp lệ."};
}

UxValidationResult ValidateTransmogWardrobeConfig(const TransmogWardrobeConfig& config, std::string_view realmKey)
{
    if (!IsValidRealmSlug(realmKey))
        return FailUx("invalid_realm_key", "Invalid realmKey.", "Mã máy chủ không hợp lệ.");
    if (!config.preservesRealStats || config.mutatesItemSerialization || !config.pureVisualOnly ||
        !config.compatibleClassCheck)
    {
        return FailUx("transmog_stat_invariant_violated",
                      "Transmog must preserve real stats and item serialization.",
                      "Ngoại trang bắt buộc giữ nguyên 100% chỉ số và dữ liệu vật phẩm.");
    }
    if (config.classicPurityGuard && config.hostExplicitPost097dSkinOptIn)
    {
        return FailUx("conflicting_classic_purity_optin",
                      "hostExplicitPost097dSkinOptIn requires classicPurityGuard to be false.",
                      "Tùy chọn trang phục hậu 0.97d yêu cầu tắt classicPurityGuard.");
    }
    if (config.slotMappings.size() > kTransmogSlotCount)
        return FailUx("too_many_transmog_slots", "Too many transmog slot mappings.", "Quá số lượng ô ngoại trang.");

    std::set<TransmogSlot> seenSlots;
    for (const auto& m : config.slotMappings)
    {
        if (!m.preservesRealStats || m.mutatesItemSerialization || !m.compatibleClassCheck)
            return FailUx("transmog_mapping_invariant_violated",
                          "Slot mapping violates real-stat or serialization lock.",
                          "Ánh xạ ô ngoại trang vi phạm khóa chỉ số thật.");
        if (!seenSlots.insert(m.equippedSlot).second)
            return FailUx("duplicate_transmog_slot", "Duplicate equippedSlot mapping in wardrobe.",
                          "Trùng lặp ô trang bị trong tủ ngoại trang.");
        if (m.displayItemRef.group < 0 || m.displayItemRef.group > 15 || m.displayItemRef.index < 0 ||
            m.displayItemRef.index > 511 || m.displayItemRef.levelVisual < 0 || m.displayItemRef.levelVisual > 15)
        {
            return FailUx("invalid_item_ref", "Transmog itemRef out of valid bounds.",
                          "Mã vật phẩm ngoại trang nằm ngoài giới hạn.");
        }
        if (realmKey == "classic" && config.classicPurityGuard && m.displayItemRef.isPost097dSkin)
        {
            return FailUx("post_097d_skin_blocked_on_classic",
                          "Post-0.97d cosmetic look is blocked on Classic.",
                          "Ngoại hình sau 0.97d bị chặn trên máy chủ Classic.");
        }
    }

    return {true, "ok", "Transmog wardrobe config valid.", "Cấu hình tủ ngoại trang hợp lệ."};
}

TransmogResolution ResolveTransmogSlotAppearance(const TransmogWardrobeConfig& config,
                                                 std::string_view realmKey,
                                                 AutoClassCode heroClass,
                                                 TransmogSlot slot,
                                                 bool lookUnlockedForMode,
                                                 CombatVenueContext venueContext)
{
    const auto fail = [](std::string_view reason) {
        return TransmogResolution{false, std::nullopt, std::string(reason), true, false};
    };

    const auto valid = ValidateTransmogWardrobeConfig(config, realmKey);
    if (!valid.valid)
        return fail(valid.reasonCode);

    if (!config.enabled)
        return fail("wardrobe_disabled");
    if (config.revertToRealLook)
        return fail("master_revert_to_real_look");
    if (ShouldHideForPvpPolicy(config, venueContext))
        return fail("pvp_real_gear_override");

    const auto it = std::find_if(config.slotMappings.begin(), config.slotMappings.end(),
                                 [slot](const TransmogSlotMapping& m) { return m.equippedSlot == slot; });
    if (it == config.slotMappings.end())
        return fail("no_mapping_for_slot");
    if (it->revertToRealLook)
        return fail("slot_revert_to_real_look");

    if (realmKey == "classic" && config.classicPurityGuard && it->displayItemRef.isPost097dSkin)
        return fail("post_097d_skin_blocked_on_classic");

    if (config.compatibleClassCheck && !it->displayItemRef.compatibleClassCodes.empty())
    {
        const auto& compat = it->displayItemRef.compatibleClassCodes;
        if (std::find(compat.begin(), compat.end(), heroClass) == compat.end())
            return fail("incompatible_hero_class");
    }

    if (!lookUnlockedForMode)
        return fail("cosmetic_not_unlocked");

    return {true, it->displayItemRef, "transmog_applied", true, false};
}

UxValidationResult ValidateDropGuideConfig(const DropGuideConfig& config, std::string_view realmKey)
{
    if (config.dataSourceMode != "live-server-config")
        return FailUx("invalid_data_source_mode", "Drop Guide must use live-server-config only.",
                      "Tra cứu rơi đồ bắt buộc dùng nguồn live-server-config.");
    if (!config.forbidStaticWikiTables || !config.requireIsActiveTrue || !config.excludeHiddenAndDisabledItems ||
        !config.filters.includeActiveOnly)
    {
        return FailUx("drop_guide_safety_violated", "Static wiki fallback or inactive drop visibility forbidden.",
                      "Không được dùng bảng wiki tĩnh hoặc hiện vật phẩm đang tắt.");
    }
    if (config.cacheTtlSeconds < 0 || config.cacheTtlSeconds > 300 || config.configRevision < 0)
        return FailUx("invalid_cache_settings", "Drop Guide cache or revision bounds invalid.",
                      "Thông số bộ nhớ đệm tra cứu rơi đồ không hợp lệ.");
    if (!IsSafeFilterQuery(config.filters.itemQuery) || !IsSafeFilterQuery(config.filters.monsterQuery))
        return FailUx("unsafe_filter_query", "Drop Guide filter contains disallowed URL or HTML.",
                      "Bộ lọc tra cứu chứa liên kết hoặc HTML không hợp lệ.");
    if (config.filters.boxCode.has_value() && !IsBoxCodeValid(*config.filters.boxCode))
        return FailUx("invalid_box_code", "Invalid Drop Guide boxCode format.", "Mã hộp boxCode không hợp lệ.");
    if (config.filters.minExcellentOptions < 0 || config.filters.minExcellentOptions > 6)
        return FailUx("invalid_min_excellent", "minExcellentOptions out of [0, 6].",
                      "Số dòng Hoàn Hảo tối thiểu ngoài [0, 6].");

    if (realmKey == "classic" || config.realmScope == "classic")
    {
        const auto& b = config.classicPureBounds;
        if (config.realmScope != "classic" || !b.enforceClassicBounds || b.minMapId != 0 || b.maxMapId != 16 ||
            b.minBloodCastleLevel != 1 || b.maxBloodCastleLevel != 6 || b.minDevilSquareLevel != 1 ||
            b.maxDevilSquareLevel != 4)
        {
            return FailUx("classic_bounds_violated",
                          "Classic 0.97d Drop Guide must enforce maps 0..16, BC 1-6, and DS 1-4.",
                          "Classic 0.97d bắt buộc giới hạn bản đồ 0..16, BC 1-6 và DS 1-4.");
        }
        if (config.filters.mapId.has_value() && (*config.filters.mapId < 0 || *config.filters.mapId > 16))
            return FailUx("classic_map_out_of_bounds", "Classic Drop Guide supports mapId 0..16 only.",
                          "Classic 0.97d chỉ hỗ trợ bản đồ 0..16.");
        if (config.filters.eventType == DropEventType::BloodCastle && config.filters.mapId.has_value() &&
            *config.filters.mapId > 16)
        {
            return FailUx("classic_map_out_of_bounds", "Classic Blood Castle map out of bounds.",
                          "Bản đồ Blood Castle vượt giới hạn Classic.");
        }
    }

    return {true, "ok", "Drop Guide config valid.", "Cấu hình tra cứu rơi đồ hợp lệ."};
}

std::vector<DropGuideEntry> QueryLiveDropGuideEntries(const DropGuideConfig& config,
                                                      const std::vector<DropGuideEntry>& liveServerRows,
                                                      bool* classicBoundsRejected)
{
    if (classicBoundsRejected != nullptr)
        *classicBoundsRejected = false;

    const auto validation = ValidateDropGuideConfig(config, config.realmScope);
    if (!validation.valid)
    {
        if (classicBoundsRejected != nullptr &&
            (validation.reasonCode == "classic_bounds_violated" ||
             validation.reasonCode == "classic_map_out_of_bounds"))
        {
            *classicBoundsRejected = true;
        }
        return {};
    }

    std::vector<DropGuideEntry> results;
    for (const auto& row : liveServerRows)
    {
        if (!row.isActive || row.isHidden || row.isDisabled)
            continue;
        if (row.realmScope != config.realmScope)
            continue;
        if (!IsSafeNoGitHubText(row.sourceLabelEn) || !IsSafeNoGitHubText(row.sourceLabelVi) ||
            !IsSafeNoGitHubText(row.itemNameEn) || !IsSafeNoGitHubText(row.itemNameVi))
        {
            continue;
        }

        if (config.realmScope == "classic")
        {
            if (row.mapId.has_value() && (*row.mapId < 0 || *row.mapId > 16))
                continue;
            if (row.eventType == DropEventType::BloodCastle && row.eventLevel.has_value() &&
                (*row.eventLevel < 1 || *row.eventLevel > 6))
            {
                continue;
            }
            if (row.eventType == DropEventType::DevilSquare && row.eventLevel.has_value() &&
                (*row.eventLevel < 1 || *row.eventLevel > 4))
            {
                continue;
            }
        }

        const auto& f = config.filters;
        if (f.itemGroup.has_value() && row.itemGroup != *f.itemGroup)
            continue;
        if (f.itemIndex.has_value() && row.itemIndex != *f.itemIndex)
            continue;
        if (f.monsterId.has_value() && row.monsterId != f.monsterId)
            continue;
        if (f.mapId.has_value() && row.mapId != f.mapId)
            continue;
        if (f.eventType.has_value() && row.eventType != f.eventType)
            continue;
        if (f.boxCode.has_value() && row.boxCode != f.boxCode)
            continue;
        if (row.minExcellentOptions < f.minExcellentOptions)
            continue;

        if (!f.itemQuery.empty() && !ContainsCaseInsensitive(row.itemNameEn, f.itemQuery) &&
            !ContainsCaseInsensitive(row.itemNameVi, f.itemQuery))
        {
            continue;
        }
        if (!f.monsterQuery.empty() && !ContainsCaseInsensitive(row.sourceLabelEn, f.monsterQuery) &&
            !ContainsCaseInsensitive(row.sourceLabelVi, f.monsterQuery))
        {
            continue;
        }

        results.push_back(row);
    }
    return results;
}
} // namespace GameLogic::Items
