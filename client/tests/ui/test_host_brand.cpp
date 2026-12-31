#include "GameShop/HostBrand.h"
#include "GameShop/HostBrandRequest.h"

#include <doctest.h>

#include <string>
#include <unordered_map>

using GameShop::FetchHostBrand;
using GameShop::HostBrand;
using GameShop::HostBrandAnswer;
using GameShop::IsAllowedBrandAssetUrl;
using GameShop::IsBrandImageBytes;
using Kind = GameShop::HostBrandAnswer::Kind;

namespace
{
const std::string kValidPng = std::string("\x89PNG\r\n\x1A\n", 8) + std::string("dummy-png-body");

GameLogic::SeasonNine::HttpGetFn MakeFetcher(std::unordered_map<std::string, std::string> routes)
{
    return [routes = std::move(routes)](const std::string& url, long) -> GameLogic::SeasonNine::HttpFetchResult
    {
        const auto it = routes.find(url);
        if (it == routes.end())
            return {};
        GameLogic::SeasonNine::HttpFetchResult res;
        res.ok = true;
        res.body = it->second;
        return res;
    };
}
} // namespace

TEST_CASE("HostBrand stays disabled by default and rejects untrusted URLs or bad images")
{
    const std::string server = "http://127.0.0.1:8080";
    REQUIRE(IsAllowedBrandAssetUrl("https://download.hnmo.au/brand/logo.png"));
    REQUIRE_FALSE(IsAllowedBrandAssetUrl("https://evil.example/logo.png"));
    REQUIRE_FALSE(IsAllowedBrandAssetUrl("https://download.hnmo.au/brand/logo.exe"));
    REQUIRE(IsBrandImageBytes(kValidPng, "png"));
    REQUIRE_FALSE(IsBrandImageBytes("not-a-png", "png"));

    const auto off = FetchHostBrand(server, {}, MakeFetcher({
        {server + "/api/website/brand-pack", R"({"enabled":false,"serverName":"","assets":[]})"},
    }));
    REQUIRE(off.kind == Kind::Disabled);
}

TEST_CASE("HostBrand loads verified brand pack, caches by URL, and drops on server switch")
{
    const std::string server = "http://127.0.0.1:8080";
    const std::string logoUrl = "https://download.hnmo.au/brand/logo.png";

    const auto loaded = FetchHostBrand(server, {}, MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":"HNMO Host","tagline":{"en":"Welcome","vi":"Chao mung"},"assets":[{"slot":"logo","url":"https://download.hnmo.au/brand/logo.png","sha256":"aaa"}]})"},
        {logoUrl, kValidPng},
    }));
    REQUIRE(loaded.kind == Kind::NewBrand);
    REQUIRE(loaded.serverName == "HNMO Host");
    REQUIRE(loaded.logoBytes == kValidPng);
    REQUIRE(loaded.logoExt == "png");

    HostBrand brand;
    brand.SetServer(server);
    REQUIRE(brand.Apply(loaded));
    REQUIRE(brand.ServerName() == "HNMO Host");

    const auto unchanged = FetchHostBrand(server, brand.LogoUrl(), MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":"HNMO Host 2","tagline":{"en":"Hi","vi":"Chao"},"assets":[{"slot":"logo","url":"https://download.hnmo.au/brand/logo.png","sha256":"aaa"}]})"},
    }));
    REQUIRE(unchanged.kind == Kind::Unchanged);
    REQUIRE(brand.Apply(unchanged));
    REQUIRE(brand.ServerName() == "HNMO Host 2");
    REQUIRE(brand.LogoBytes() == kValidPng);

    REQUIRE(brand.SetServer("http://127.0.0.1:8081"));
    REQUIRE(brand.ServerName().empty());
    REQUIRE(brand.LogoBytes().empty());
}
