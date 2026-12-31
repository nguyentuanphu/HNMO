// doctest unit tests for the prices the server charges in the cash shop, with the message its own writer makes
// (server-answers/cash-shop-prices.json): the host changed the first option of package 98 and its coin.

#include <doctest.h>

#include <cstdint>
#include <fstream>
#include <iterator>
#include <string>
#include <vector>

#include "GameShop/ServerShopPrices.h"

using GameShop::ServerShopPrices;

namespace
{
std::vector<std::uint8_t> ServerMessage()
{
    std::ifstream file(MU_SERVER_ANSWERS_DIR "/cash-shop-prices.json");
    const std::string json{std::istreambuf_iterator<char>(file), {}};
    const std::size_t begin = json.find("\"C2");
    REQUIRE(begin != std::string::npos);
    const std::string hex = json.substr(begin + 1, json.find('"', begin + 1) - begin - 1);
    std::vector<std::uint8_t> message;
    for (std::size_t i = 0; i + 1 < hex.size(); i += 2)
        message.push_back(static_cast<std::uint8_t>(std::stoi(hex.substr(i, 2), nullptr, 16)));
    return message;
}

int PriceOf(const ServerShopPrices& prices, int package, int option)
{
    const auto price = prices.Of(package, option);
    return price ? price->price : -1;
}
} // namespace

TEST_CASE("the shop takes the server's price and coin [ui][ingameshop]")
{
    ServerShopPrices prices;
    CHECK_FALSE(prices.Of(98, 37));
    CHECK(prices.Add(ServerMessage()) == 7u);
    CHECK(PriceOf(prices, 98, 37) == 250);
    CHECK(PriceOf(prices, 98, 38) == 400);
    CHECK(prices.Of(98, 37)->cashType == 509);
    CHECK(PriceOf(prices, 162, 0) == 500);
    CHECK(prices.Of(162, 0)->cashType == 508);
    CHECK_FALSE(prices.Of(4711, 0));
    CHECK(std::wstring(ServerShopPrices::UnitOf(509)) == L"W Coin(P)");

    prices.Clear();
    CHECK_FALSE(prices.Of(98, 37));
}

TEST_CASE("a list of prices with a missing part is not shown [ui][ingameshop]")
{
    ServerShopPrices prices;
    std::vector<std::uint8_t> first = ServerMessage();
    first[9] = 4; // four prices in all, three are here
    CHECK_FALSE(prices.Add(first));
    CHECK_FALSE(prices.Of(98, 37));

    std::vector<std::uint8_t> later = first;
    later[11] = 5;
    CHECK_FALSE(prices.Add(later));
    CHECK_FALSE(prices.Of(98, 37));

    std::vector<std::uint8_t> last = first;
    last[11] = 3;
    last[13] = 1;
    CHECK(prices.Add(last) == 7u);
    CHECK(PriceOf(prices, 98, 37) == 250);
}

TEST_CASE("a cut message of prices is ignored [ui][ingameshop]")
{
    ServerShopPrices prices;
    std::vector<std::uint8_t> message = ServerMessage();
    message.pop_back();
    CHECK_FALSE(prices.Add(message));
    CHECK_FALSE(prices.Add(std::vector<std::uint8_t>(5)));
}

TEST_CASE("hidden or server-omitted packages are filtered out from X-Shop display [ui][ingameshop]")
{
    ServerShopPrices prices;

    // Before server catalog arrives, explicit script hidden/deleted flags filter items out while active ones remain.
    CHECK_FALSE(prices.HasCatalog());
    CHECK(prices.IsPackageForSale(98, ServerShopPrices::kSalesFlagForSale, ServerShopPrices::kDeleteFlagActive));
    CHECK_FALSE(prices.IsPackageForSale(98, ServerShopPrices::kSalesFlagNotForSale, ServerShopPrices::kDeleteFlagActive));
    CHECK_FALSE(prices.IsPackageForSale(98, ServerShopPrices::kSalesFlagForSale, ServerShopPrices::kDeleteFlagDeleted));

    // Once the live server catalog (D2 16) arrives containing 98 & 162, omitted package 4711 is hidden from X-Shop.
    REQUIRE(prices.Add(ServerMessage()) == 7u);
    CHECK(prices.HasCatalog());
    CHECK(prices.ContainsPackage(98));
    CHECK(prices.ContainsPackage(162));
    CHECK_FALSE(prices.ContainsPackage(4711));
    CHECK(prices.IsPackageForSale(98));
    CHECK(prices.IsPackageForSale(162));
    CHECK_FALSE(prices.IsPackageForSale(4711));

    // Clearing the server prices resets live-catalog filtering cleanly.
    prices.Clear();
    CHECK_FALSE(prices.HasCatalog());
    CHECK(prices.IsPackageForSale(4711));
}

TEST_CASE("buy request fields match server PurchaseAsync across single-option, multi-option, and bundle packages [ui][ingameshop]")
{
    ServerShopPrices prices;
    REQUIRE(prices.Add(ServerMessage()) == 7u);

    // 1. Multi-option package 98 selecting second option 38 (price 400, W Coin(P)=509) with option ItemIndex.
    //    Verifies stale packageItemCode is overridden by selected option's itemIndex and ProductMainIndex == 38.
    int effectivePrice = 0;
    const auto multi = prices.ResolveBuyPacketFields(
        /*packageSeq=*/98, /*displayCategorySeq=*/5, /*priceCount=*/2, /*selectedPriceSeq=*/38,
        /*packageItemCode=*/0xFFFF, /*optionItemCode=*/(14 * 512 + 13), /*fallbackScriptCashType=*/508,
        /*fallbackScriptPrice=*/100, &effectivePrice);
    CHECK(multi.packageMainIndex == 98u);
    CHECK(multi.category == 5u);
    CHECK(multi.productMainIndex == 38u);
    CHECK(multi.itemIndex == static_cast<std::uint16_t>(14 * 512 + 13));
    CHECK(multi.coinIndex == 509u);
    CHECK(multi.mileageFlag == 0u);
    CHECK(effectivePrice == 400);

    // 2. Multi-option package 98 selecting first option 37 where host changed price 100 -> 250 and coin 508 -> 509.
    const auto multiOpt1 = prices.ResolveBuyPacketFields(
        98, 5, 2, 37, 0xFFFF, static_cast<std::uint16_t>(14 * 512 + 13), 508, 100, &effectivePrice);
    CHECK(multiOpt1.productMainIndex == 37u);
    CHECK(multiOpt1.coinIndex == 509u);
    CHECK(effectivePrice == 250);

    // 3. Bundle package 162 (`PriceCount == 1`, `ProductMainIndex == 0`, bundle `ItemIndex` 0/65535 -> server null, W Coin(C)=508).
    const auto bundle = prices.ResolveBuyPacketFields(
        162, 7, 1, 0, 65535, 0, 0, 999, &effectivePrice);
    CHECK(bundle.packageMainIndex == 162u);
    CHECK(bundle.productMainIndex == 0u);
    CHECK(bundle.itemIndex == 65535u);
    CHECK(bundle.coinIndex == 508u);
    CHECK(effectivePrice == 500);

    // 4. Single-option non-bundle package before server prices arrive uses script fallback CoinIndex and ProductMainIndex == 0.
    ServerShopPrices offline;
    const auto singleOffline = offline.ResolveBuyPacketFields(
        201, 3, 1, 0, static_cast<std::uint16_t>(13 * 512 + 64), 0, 508, 300, &effectivePrice);
    CHECK(singleOffline.packageMainIndex == 201u);
    CHECK(singleOffline.productMainIndex == 0u);
    CHECK(singleOffline.itemIndex == static_cast<std::uint16_t>(13 * 512 + 64));
    CHECK(singleOffline.coinIndex == 508u);
    CHECK(effectivePrice == 300);
}
