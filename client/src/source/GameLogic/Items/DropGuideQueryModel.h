// <copyright file="DropGuideQueryModel.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include "GameLogic/Items/GearComparisonAndTransmog.h"

#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace GameLogic::Items
{
struct DropGuideDisplayRow
{
    std::string dropId;
    DropSourceType sourceType = DropSourceType::Monster;
    std::string sourceLabel;
    std::string itemName;
    int itemGroup = 0;
    int itemIndex = 0;
    int minItemLevel = 0;
    int maxItemLevel = 0;
    std::optional<int> mapId;
    std::optional<int> eventLevel;
    std::optional<int> dropRateBasisPoints;
    std::string rateBadgeText;
};

struct DropGuideQueryPage
{
    std::vector<DropGuideDisplayRow> rows;
    std::size_t totalMatches = 0;
    std::size_t pageIndex = 0;
    std::size_t pageSize = 20;
    std::size_t totalPages = 0;
    std::int64_t configRevision = 0;
    bool classicBoundsRejected = false;
    bool cacheExpired = false;
    std::string noticeText;
    std::string emptyText;
};

struct DropGuideCatalogLoadResult
{
    bool accepted = false;
    bool invalidatedPreviousCache = false;
    std::int64_t configRevision = 0;
    std::size_t activeEntryCount = 0;
    std::string errorCode;
};

/// Pure-C++ In-Game Drop Guide Filter & Query Model backed strictly by live server JSON payloads (zero static wiki tables).
class DropGuideQueryModel
{
public:
    /// Parses and caches live server drop guide payload; rejects static-wiki or malformed JSON fail-closed.
    DropGuideCatalogLoadResult LoadLiveServerCatalogJson(std::string_view jsonText, std::int64_t nowUnixSeconds);

    /// Updates filters safely (rejecting unsafe HTML/URLs or out-of-bounds Classic 0.97d map/event queries).
    UxValidationResult SetFilters(const DropGuideFilters& filters);
    void SetLocale(std::string_view locale);
    void ClearFilters();

    /// Executes filtered query against cached live rows; notifies caller when cache TTL expired.
    [[nodiscard]] DropGuideQueryPage ExecuteQuery(std::int64_t nowUnixSeconds,
                                                  std::size_t pageIndex = 0,
                                                  std::size_t pageSize = 20) const;

    [[nodiscard]] bool HasLiveCatalog() const { return m_hasCatalog; }
    [[nodiscard]] bool IsCacheFresh(std::int64_t nowUnixSeconds) const;
    [[nodiscard]] const DropGuideConfig& Config() const { return m_config; }
    [[nodiscard]] std::size_t CachedEntryCount() const { return m_entries.size(); }

private:
    bool m_hasCatalog = false;
    DropGuideConfig m_config;
    std::vector<DropGuideEntry> m_entries;
    std::string m_locale = "en";
    std::int64_t m_loadedAtUnixSeconds = 0;
};

[[nodiscard]] std::optional<DropEventType> ParseDropEventType(std::string_view text);
[[nodiscard]] std::optional<DropSourceType> ParseDropSourceType(std::string_view text);
[[nodiscard]] std::string FormatDropRateBadge(std::optional<int> basisPoints, bool showExactRates, std::string_view locale);
} // namespace GameLogic::Items
