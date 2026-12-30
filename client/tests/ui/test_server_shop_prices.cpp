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
