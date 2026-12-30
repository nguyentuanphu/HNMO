#include "doctest.h"

#include "GameLogic/Items/DropGuideQueryModel.h"

#include <string>

namespace
{
using namespace GameLogic::Items;

std::string MakeCatalogPayload(std::string_view realmScope,
                               std::string_view dataSourceMode,
                               bool forbidStaticWikiTables,
                               int configRevision,
                               bool showExactRates,
                               int firstRateBp)
{
    return std::string("{") +
           "\"enabled\":true,"
           "\"dataSourceMode\":\"" +
           std::string(dataSourceMode) + "\","
           "\"forbidStaticWikiTables\":" +
           (forbidStaticWikiTables ? "true" : "false") +
           ","
           "\"requireIsActiveTrue\":true,"
           "\"excludeHiddenAndDisabledItems\":true,"
           "\"realmScope\":\"" +
           std::string(realmScope) +
           "\","
           "\"configRevision\":" +
           std::to_string(configRevision) +
           ","
           "\"cacheTtlSeconds\":60,"
           "\"showExactRates\":" +
           (showExactRates ? "true" : "false") +
           ","
           "\"entries\":["
           "{\"dropId\":\"row-chaos\",\"isActive\":true,\"isHidden\":false,\"isDisabled\":false,"
           "\"realmScope\":\"" +
           std::string(realmScope) +
           "\",\"sourceType\":\"monster\","
           "\"sourceLabelEn\":\"Ice Queen\",\"sourceLabelVi\":\"Nữ Hoàng Băng\","
           "\"itemGroup\":12,\"itemIndex\":15,\"itemNameEn\":\"Jewel of Chaos\",\"itemNameVi\":\"Ngọc Hỗn Nguyên\","
           "\"minItemLevel\":0,\"maxItemLevel\":0,\"mapId\":2,\"monsterId\":19,\"showExactRate\":true,"
           "\"dropRateBasisPoints\":" +
           std::to_string(firstRateBp) +
           "},"
           "{\"dropId\":\"row-kundun-box\",\"isActive\":true,\"isHidden\":false,\"isDisabled\":false,"
           "\"realmScope\":\"" +
           std::string(realmScope) +
           "\",\"sourceType\":\"box\","
           "\"sourceLabelEn\":\"Box of Luck\",\"sourceLabelVi\":\"Hộp May Mắn\","
           "\"itemGroup\":14,\"itemIndex\":13,\"itemNameEn\":\"Jewel of Bless\",\"itemNameVi\":\"Ngọc Ước Nguyện\","
           "\"minItemLevel\":0,\"maxItemLevel\":0,\"mapId\":2,\"boxCode\":\"box-luck-1\",\"showExactRate\":true,"
           "\"dropRateBasisPoints\":125},"
           "{\"dropId\":\"row-inactive\",\"isActive\":false,\"isHidden\":false,\"isDisabled\":false,"
           "\"realmScope\":\"" +
           std::string(realmScope) +
           "\",\"sourceType\":\"monster\","
           "\"sourceLabelEn\":\"Ghost\",\"sourceLabelVi\":\"Ma\","
           "\"itemGroup\":14,\"itemIndex\":14,\"itemNameEn\":\"Jewel of Soul\",\"itemNameVi\":\"Ngọc Tâm Linh\","
           "\"minItemLevel\":0,\"maxItemLevel\":0,\"mapId\":2,\"showExactRate\":true,\"dropRateBasisPoints\":500},"
           "{\"dropId\":\"row-disabled\",\"isActive\":true,\"isHidden\":false,\"isDisabled\":true,"
           "\"realmScope\":\"" +
           std::string(realmScope) +
           "\",\"sourceType\":\"monster\","
           "\"sourceLabelEn\":\"Disabled\",\"sourceLabelVi\":\"Tắt\","
           "\"itemGroup\":14,\"itemIndex\":16,\"itemNameEn\":\"Jewel of Life\",\"itemNameVi\":\"Ngọc Sinh Mệnh\","
           "\"minItemLevel\":0,\"maxItemLevel\":0,\"mapId\":2,\"showExactRate\":true,\"dropRateBasisPoints\":900},"
           "{\"dropId\":\"row-modern-map\",\"isActive\":true,\"isHidden\":false,\"isDisabled\":false,"
           "\"realmScope\":\"" +
           std::string(realmScope) +
           "\",\"sourceType\":\"map\","
           "\"sourceLabelEn\":\"Modern Map\",\"sourceLabelVi\":\"Bản đồ mới\","
           "\"itemGroup\":0,\"itemIndex\":19,\"itemNameEn\":\"Divine Sword\",\"itemNameVi\":\"Kiếm Thần\","
           "\"minItemLevel\":0,\"maxItemLevel\":0,\"mapId\":57,\"showExactRate\":true,\"dropRateBasisPoints\":50}"
           "]}";
}
} // namespace

TEST_CASE("DGM-01/02 DropGuideQueryModel parses live server JSON, invalidates on revision, & masks wiki payloads [gamelogic][drop-guide]")
{
    DropGuideQueryModel model;

    // Static wiki or forbidStaticWikiTables=false MUST be rejected fail-closed.
    CHECK(model.LoadLiveServerCatalogJson(MakeCatalogPayload("s6", "static-wiki", true, 1, true, 250), 1000).errorCode ==
          "invalid_data_source_mode");
    CHECK(model.LoadLiveServerCatalogJson(MakeCatalogPayload("s6", "live-server-config", false, 1, true, 250), 1000)
              .errorCode == "drop_guide_safety_violated");
    CHECK_FALSE(model.HasLiveCatalog());

    // Live payload loads only active, non-hidden, non-disabled rows (3 active rows out of 5).
    const auto load1 =
        model.LoadLiveServerCatalogJson(MakeCatalogPayload("s6", "live-server-config", true, 1, true, 250), 1000);
    REQUIRE(load1.accepted);
    CHECK_FALSE(load1.invalidatedPreviousCache);
    CHECK(load1.activeEntryCount == 3);

    const auto page1 = model.ExecuteQuery(1010, 0, 10);
    CHECK_FALSE(page1.cacheExpired);
    CHECK(page1.configRevision == 1);
    REQUIRE(page1.totalMatches == 3);
    CHECK(page1.rows[0].dropId == "row-chaos");
    CHECK(page1.rows[0].rateBadgeText == "2.50%");

    // Live server config update bumps revision -> invalidates previous cache immediately.
    const auto load2 =
        model.LoadLiveServerCatalogJson(MakeCatalogPayload("s6", "live-server-config", true, 2, false, 400), 1020);
    REQUIRE(load2.accepted);
    CHECK(load2.invalidatedPreviousCache);
    CHECK(load2.configRevision == 2);

    model.SetLocale("vi");
    const auto page2 = model.ExecuteQuery(1025, 0, 2);
    CHECK(page2.configRevision == 2);
    CHECK(page2.totalPages == 2);
    CHECK(page2.rows.size() == 2);
    CHECK_FALSE(page2.rows[0].dropRateBasisPoints.has_value()); // masked when showExactRates=false
    CHECK(page2.rows[0].rateBadgeText == "Đang hoạt động");
    CHECK(page2.rows[0].itemName == "Ngọc Hỗn Nguyên");

    // Cache expiration detected when now > loaded + 60s.
    CHECK_FALSE(model.ExecuteQuery(1020 + 61, 0, 10).cacheExpired == false);
}

TEST_CASE("DGM-03/04 DropGuideQueryModel filters by query/box/map and enforces Classic 0.97d bounds [gamelogic][drop-guide]")
{
    DropGuideQueryModel model;
    REQUIRE(model.LoadLiveServerCatalogJson(MakeCatalogPayload("classic", "live-server-config", true, 3, true, 300), 500)
                .accepted);

    // Classic bounds automatically hide mapId=57 row even without filter, keeping only mapId <= 16.
    CHECK(model.ExecuteQuery(505).totalMatches == 2);

    // Requesting Classic out-of-bounds mapId=17 is rejected immediately.
    DropGuideFilters badClassicFilter;
    badClassicFilter.mapId = 17;
    CHECK(model.SetFilters(badClassicFilter).reasonCode == "classic_map_out_of_bounds");

    // Filter by boxCode matches exact Box of Luck entry cleanly.
    DropGuideFilters boxFilter;
    boxFilter.boxCode = "box-luck-1";
    CHECK(model.SetFilters(boxFilter).valid);
    const auto boxRes = model.ExecuteQuery(505);
    REQUIRE(boxRes.totalMatches == 1);
    CHECK(boxRes.rows[0].dropId == "row-kundun-box");

    // Filter by EN or VI substring works after clearing box filter.
    model.ClearFilters();
    DropGuideFilters textFilter;
    textFilter.itemQuery = "chaos";
    CHECK(model.SetFilters(textFilter).valid);
    const auto textRes = model.ExecuteQuery(505);
    REQUIRE(textRes.totalMatches == 1);
    CHECK(textRes.rows[0].dropId == "row-chaos");
}
