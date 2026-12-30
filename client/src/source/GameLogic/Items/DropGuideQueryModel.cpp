// <copyright file="DropGuideQueryModel.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "GameLogic/Items/DropGuideQueryModel.h"

#include "json.hpp"

#include <algorithm>
#include <cstdio>

namespace GameLogic::Items
{
namespace
{
using nlohmann::json;

DropGuideCatalogLoadResult FailCatalog(std::string_view code)
{
    return {false, false, 0, 0, std::string(code)};
}
} // namespace

std::optional<DropEventType> ParseDropEventType(std::string_view text)
{
    if (text == "blood_castle")
        return DropEventType::BloodCastle;
    if (text == "devil_square")
        return DropEventType::DevilSquare;
    if (text == "chaos_castle")
        return DropEventType::ChaosCastle;
    if (text == "world_boss")
        return DropEventType::WorldBoss;
    if (text == "invasion")
        return DropEventType::Invasion;
    if (text == "castle_siege")
        return DropEventType::CastleSiege;
    if (text == "quest")
        return DropEventType::Quest;
    if (text == "other")
        return DropEventType::Other;
    return std::nullopt;
}

std::optional<DropSourceType> ParseDropSourceType(std::string_view text)
{
    if (text == "monster")
        return DropSourceType::Monster;
    if (text == "map")
        return DropSourceType::Map;
    if (text == "event")
        return DropSourceType::Event;
    if (text == "box")
        return DropSourceType::Box;
    return std::nullopt;
}

std::string FormatDropRateBadge(std::optional<int> basisPoints, bool showExactRates, std::string_view locale)
{
    if (!showExactRates || !basisPoints.has_value())
        return (locale == "vi") ? "Đang hoạt động" : "Active Drop";

    const int clamped = std::clamp(*basisPoints, 0, 10000);
    const int whole = clamped / 100;
    const int frac = clamped % 100;
    char buf[24];
    std::snprintf(buf, sizeof(buf), "%d.%02d%%", whole, frac);
    return std::string(buf);
}

DropGuideCatalogLoadResult DropGuideQueryModel::LoadLiveServerCatalogJson(std::string_view jsonText,
                                                                           std::int64_t nowUnixSeconds)
{
    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
        return FailCatalog("json_parse_error");

    if (!parsed.contains("enabled") || !parsed["enabled"].is_boolean() ||
        !parsed.contains("dataSourceMode") || !parsed["dataSourceMode"].is_string() ||
        !parsed.contains("forbidStaticWikiTables") || !parsed["forbidStaticWikiTables"].is_boolean() ||
        !parsed.contains("requireIsActiveTrue") || !parsed["requireIsActiveTrue"].is_boolean() ||
        !parsed.contains("excludeHiddenAndDisabledItems") || !parsed["excludeHiddenAndDisabledItems"].is_boolean() ||
        !parsed.contains("realmScope") || !parsed["realmScope"].is_string() ||
        !parsed.contains("configRevision") || !parsed["configRevision"].is_number_integer() ||
        !parsed.contains("cacheTtlSeconds") || !parsed["cacheTtlSeconds"].is_number_integer() ||
        !parsed.contains("showExactRates") || !parsed["showExactRates"].is_boolean() ||
        !parsed.contains("entries") || !parsed["entries"].is_array())
    {
        return FailCatalog("missing_required_fields");
    }

    DropGuideConfig nextConfig;
    nextConfig.enabled = parsed["enabled"].get<bool>();
    nextConfig.dataSourceMode = parsed["dataSourceMode"].get<std::string>();
    nextConfig.forbidStaticWikiTables = parsed["forbidStaticWikiTables"].get<bool>();
    nextConfig.requireIsActiveTrue = parsed["requireIsActiveTrue"].get<bool>();
    nextConfig.excludeHiddenAndDisabledItems = parsed["excludeHiddenAndDisabledItems"].get<bool>();
    nextConfig.realmScope = parsed["realmScope"].get<std::string>();
    nextConfig.configRevision = parsed["configRevision"].get<std::int64_t>();
    nextConfig.cacheTtlSeconds = parsed["cacheTtlSeconds"].get<int>();
    nextConfig.showExactRates = parsed["showExactRates"].get<bool>();

    const auto cfgValidation = ValidateDropGuideConfig(nextConfig, nextConfig.realmScope);
    if (!cfgValidation.valid)
        return FailCatalog(cfgValidation.reasonCode);

    std::vector<DropGuideEntry> validEntries;
    for (const auto& item : parsed["entries"])
    {
        if (!item.is_object())
            return FailCatalog("invalid_entry_type");

        if (!item.contains("dropId") || !item["dropId"].is_string() ||
            !item.contains("isActive") || !item["isActive"].is_boolean() ||
            !item.contains("isHidden") || !item["isHidden"].is_boolean() ||
            !item.contains("isDisabled") || !item["isDisabled"].is_boolean() ||
            !item.contains("realmScope") || !item["realmScope"].is_string() ||
            !item.contains("sourceType") || !item["sourceType"].is_string() ||
            !item.contains("sourceLabelEn") || !item["sourceLabelEn"].is_string() ||
            !item.contains("sourceLabelVi") || !item["sourceLabelVi"].is_string() ||
            !item.contains("itemGroup") || !item["itemGroup"].is_number_integer() ||
            !item.contains("itemIndex") || !item["itemIndex"].is_number_integer() ||
            !item.contains("itemNameEn") || !item["itemNameEn"].is_string() ||
            !item.contains("itemNameVi") || !item["itemNameVi"].is_string() ||
            !item.contains("minItemLevel") || !item["minItemLevel"].is_number_integer() ||
            !item.contains("maxItemLevel") || !item["maxItemLevel"].is_number_integer() ||
            !item.contains("showExactRate") || !item["showExactRate"].is_boolean())
        {
            return FailCatalog("incomplete_drop_entry");
        }

        const auto srcType = ParseDropSourceType(item["sourceType"].get<std::string>());
        if (!srcType)
            return FailCatalog("unknown_source_type");

        DropGuideEntry entry;
        entry.dropId = item["dropId"].get<std::string>();
        entry.isActive = item["isActive"].get<bool>();
        entry.isHidden = item["isHidden"].get<bool>();
        entry.isDisabled = item["isDisabled"].get<bool>();
        entry.realmScope = item["realmScope"].get<std::string>();
        entry.sourceType = *srcType;
        entry.sourceLabelEn = item["sourceLabelEn"].get<std::string>();
        entry.sourceLabelVi = item["sourceLabelVi"].get<std::string>();
        entry.itemGroup = item["itemGroup"].get<int>();
        entry.itemIndex = item["itemIndex"].get<int>();
        entry.itemNameEn = item["itemNameEn"].get<std::string>();
        entry.itemNameVi = item["itemNameVi"].get<std::string>();
        entry.minItemLevel = item["minItemLevel"].get<int>();
        entry.maxItemLevel = item["maxItemLevel"].get<int>();
        entry.minExcellentOptions = item.value("minExcellentOptions", 0);
        entry.showExactRate = item["showExactRate"].get<bool>();

        if (item.contains("mapId") && item["mapId"].is_number_integer())
            entry.mapId = item["mapId"].get<int>();
        if (item.contains("monsterId") && item["monsterId"].is_number_integer())
            entry.monsterId = item["monsterId"].get<int>();
        if (item.contains("eventType") && item["eventType"].is_string())
        {
            const auto ev = ParseDropEventType(item["eventType"].get<std::string>());
            if (!ev)
                return FailCatalog("unknown_event_type");
            entry.eventType = *ev;
        }
        if (item.contains("eventLevel") && item["eventLevel"].is_number_integer())
            entry.eventLevel = item["eventLevel"].get<int>();
        if (item.contains("boxCode") && item["boxCode"].is_string())
            entry.boxCode = item["boxCode"].get<std::string>();
        if (item.contains("dropRateBasisPoints") && item["dropRateBasisPoints"].is_number_integer())
            entry.dropRateBasisPoints = item["dropRateBasisPoints"].get<int>();

        // Server/client safety boundary: never cache inactive, hidden, disabled, or unsafe-text rows.
        if (!entry.isActive || entry.isHidden || entry.isDisabled)
            continue;
        if (!IsSafeNoGitHubText(entry.sourceLabelEn) || !IsSafeNoGitHubText(entry.sourceLabelVi) ||
            !IsSafeNoGitHubText(entry.itemNameEn) || !IsSafeNoGitHubText(entry.itemNameVi))
        {
            return FailCatalog("unsafe_entry_text");
        }

        validEntries.push_back(std::move(entry));
    }

    const bool invalidated = m_hasCatalog && (m_config.configRevision != nextConfig.configRevision);
    const auto preservedFilters = m_config.filters;
    m_config = std::move(nextConfig);
    m_config.filters = preservedFilters;
    m_entries = std::move(validEntries);
    m_hasCatalog = true;
    m_loadedAtUnixSeconds = nowUnixSeconds;

    return {true, invalidated, m_config.configRevision, m_entries.size(), "ok"};
}

UxValidationResult DropGuideQueryModel::SetFilters(const DropGuideFilters& filters)
{
    DropGuideConfig probe = m_config;
    probe.filters = filters;
    const auto validation = ValidateDropGuideConfig(probe, probe.realmScope);
    if (!validation.valid)
        return validation;
    m_config.filters = filters;
    m_config.filters.includeActiveOnly = true;
    return validation;
}

void DropGuideQueryModel::SetLocale(std::string_view locale)
{
    m_locale = (locale == "vi") ? "vi" : "en";
}

void DropGuideQueryModel::ClearFilters()
{
    m_config.filters = DropGuideFilters{};
}

bool DropGuideQueryModel::IsCacheFresh(std::int64_t nowUnixSeconds) const
{
    if (!m_hasCatalog)
        return false;
    if (nowUnixSeconds < m_loadedAtUnixSeconds)
        return false;
    return (nowUnixSeconds - m_loadedAtUnixSeconds) <= m_config.cacheTtlSeconds;
}

DropGuideQueryPage DropGuideQueryModel::ExecuteQuery(std::int64_t nowUnixSeconds,
                                                     std::size_t pageIndex,
                                                     std::size_t pageSize) const
{
    DropGuideQueryPage page;
    page.pageSize = std::clamp<std::size_t>(pageSize, 1, 100);
    page.configRevision = m_config.configRevision;
    page.cacheExpired = !IsCacheFresh(nowUnixSeconds);

    const auto noticeCopy = GetDropGuideLiveNoticeCopy();
    const auto emptyCopy = GetDropGuideEmptyCopy();
    page.noticeText = (m_locale == "vi") ? noticeCopy.vi : noticeCopy.en;
    page.emptyText = (m_locale == "vi") ? emptyCopy.vi : emptyCopy.en;

    if (!m_hasCatalog || !m_config.enabled)
        return page;

    bool boundsRejected = false;
    auto matched = QueryLiveDropGuideEntries(m_config, m_entries, &boundsRejected);
    page.classicBoundsRejected = boundsRejected;
    if (matched.empty())
        return page;

    std::sort(matched.begin(), matched.end(), [this](const DropGuideEntry& a, const DropGuideEntry& b) {
        const int rateA = a.dropRateBasisPoints.value_or(-1);
        const int rateB = b.dropRateBasisPoints.value_or(-1);
        if (rateA != rateB)
            return rateA > rateB;
        const std::string& nameA = (m_locale == "vi") ? a.itemNameVi : a.itemNameEn;
        const std::string& nameB = (m_locale == "vi") ? b.itemNameVi : b.itemNameEn;
        if (nameA != nameB)
            return nameA < nameB;
        return a.dropId < b.dropId;
    });

    page.totalMatches = matched.size();
    page.totalPages = (page.totalMatches + page.pageSize - 1) / page.pageSize;
    page.pageIndex = (pageIndex < page.totalPages) ? pageIndex : 0;

    const std::size_t start = page.pageIndex * page.pageSize;
    const std::size_t end = std::min(start + page.pageSize, matched.size());
    for (std::size_t i = start; i < end; ++i)
    {
        const auto& src = matched[i];
        const bool showRate = m_config.showExactRates && src.showExactRate;
        DropGuideDisplayRow row;
        row.dropId = src.dropId;
        row.sourceType = src.sourceType;
        row.sourceLabel = (m_locale == "vi") ? src.sourceLabelVi : src.sourceLabelEn;
        row.itemName = (m_locale == "vi") ? src.itemNameVi : src.itemNameEn;
        row.itemGroup = src.itemGroup;
        row.itemIndex = src.itemIndex;
        row.minItemLevel = src.minItemLevel;
        row.maxItemLevel = src.maxItemLevel;
        row.mapId = src.mapId;
        row.eventLevel = src.eventLevel;
        row.dropRateBasisPoints = showRate ? src.dropRateBasisPoints : std::nullopt;
        row.rateBadgeText = FormatDropRateBadge(src.dropRateBasisPoints, showRate, m_locale);
        page.rows.push_back(std::move(row));
    }

    return page;
}
} // namespace GameLogic::Items
