#include "GameShop/HostBrand.h"
#include "GameShop/HostBrandRequest.h"

#include <doctest.h>
#include <openssl/sha.h>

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

std::string Sha256Hex(const std::string& bytes)
{
    unsigned char digest[SHA256_DIGEST_LENGTH]{};
    SHA256(reinterpret_cast<const unsigned char*>(bytes.data()), bytes.size(), digest);
    static constexpr char kHex[] = "0123456789abcdef";
    std::string out(SHA256_DIGEST_LENGTH * 2, '0');
    for (std::size_t i = 0; i < SHA256_DIGEST_LENGTH; ++i)
    {
        out[i * 2] = kHex[(digest[i] >> 4) & 0x0F];
        out[i * 2 + 1] = kHex[digest[i] & 0x0F];
    }
    return out;
}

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

TEST_CASE("HostBrand stays disabled by default and rejects untrusted URLs, bad sha256, or bad images")
{
    const std::string server = "http://127.0.0.1:8080";
    REQUIRE(IsAllowedBrandAssetUrl("https://download.hnmo.au/brand/logo.png"));
    REQUIRE_FALSE(IsAllowedBrandAssetUrl("https://evil.example/logo.png"));
    REQUIRE_FALSE(IsAllowedBrandAssetUrl("https://download.hnmo.au/brand/logo.exe"));
    REQUIRE_FALSE(IsAllowedBrandAssetUrl("https://download.hnmo.au/brand/../secret.png"));
    REQUIRE_FALSE(IsAllowedBrandAssetUrl("https://download.hnmo.au/brand/logo.png?x=1"));
    REQUIRE_FALSE(IsAllowedBrandAssetUrl("https://download.hnmo.au/brand/logo(1).png"));
    REQUIRE(IsBrandImageBytes(kValidPng, "png"));
    REQUIRE_FALSE(IsBrandImageBytes("not-a-png", "png"));

    const auto off = FetchHostBrand(server, {}, {}, MakeFetcher({
        {server + "/api/website/brand-pack", R"({"enabled":false,"serverName":"","assets":[]})"},
    }));
    REQUIRE(off.kind == Kind::Disabled);

    const std::string wrongSha(64, '0');
    const auto badSha = FetchHostBrand(server, {}, {}, MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":"HNMO Host","assets":[{"slot":"logo","url":"https://download.hnmo.au/brand/logo.png","sha256":")" + wrongSha + R"("}]})"},
        {"https://download.hnmo.au/brand/logo.png", kValidPng},
    }));
    REQUIRE(badSha.kind == Kind::NewBrand);
    REQUIRE(badSha.logoBytes.empty());

    const auto nonObjAsset = FetchHostBrand(server, {}, {}, MakeFetcher({
        {server + "/api/website/brand-pack", R"({"enabled":true,"serverName":"HNMO Host","assets":["bad"]})"},
    }));
    REQUIRE(nonObjAsset.kind == Kind::Disabled);
}

TEST_CASE("HostBrand loads verified brand pack, counts UTF-8 chars for 40-char limit, caches by URL, and drops on server switch")
{
    const std::string server = "http://127.0.0.1:8080";
    const std::string logoUrl = "https://download.hnmo.au/brand/logo.png";
    const std::string goodSha = Sha256Hex(kValidPng);

    // 40 UTF-8 characters (80 bytes): must be accepted.
    std::string fortyViChars;
    for (int i = 0; i < 40; ++i)
        fortyViChars += "\xC4\x90";

    const auto loaded = FetchHostBrand(server, {}, {}, MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":")" + fortyViChars + R"(","tagline":{"en":"Welcome","vi":"Chao mung"},"assets":[{"slot":"logo","url":"https://download.hnmo.au/brand/logo.png","sha256":")" + goodSha + R"("}]})"},
        {logoUrl, kValidPng},
    }));
    REQUIRE(loaded.kind == Kind::NewBrand);
    REQUIRE(loaded.serverName == fortyViChars);
    REQUIRE(loaded.logoBytes == kValidPng);
    REQUIRE(loaded.logoExt == "png");

    // 41 UTF-8 characters: must be rejected.
    const std::string fortyOneViChars = fortyViChars + "\xC4\x90";
    const auto tooLong = FetchHostBrand(server, {}, {}, MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":")" + fortyOneViChars + R"(","assets":[]})"},
    }));
    REQUIRE(tooLong.kind == Kind::Disabled);

    // Tagline UTF-8 character limit (200 chars accepted, 201 chars rejected).
    std::string twoHundredViChars;
    for (int i = 0; i < 200; ++i)
        twoHundredViChars += "\xC4\x90";
    const auto taglineAtLimit = FetchHostBrand(server, {}, {}, MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":"HNMO Host","tagline":{"en":")" + twoHundredViChars + R"(","vi":")" + twoHundredViChars + R"("},"assets":[]})"},
    }));
    REQUIRE(taglineAtLimit.kind == Kind::NewBrand);
    REQUIRE(taglineAtLimit.taglineEn == twoHundredViChars);
    REQUIRE(taglineAtLimit.taglineVi == twoHundredViChars);

    const std::string twoHundredOneViChars = twoHundredViChars + "\xC4\x90";
    const auto taglineOverLimitEn = FetchHostBrand(server, {}, {}, MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":"HNMO Host","tagline":{"en":")" + twoHundredOneViChars + R"(","vi":"Chao"},"assets":[]})"},
    }));
    REQUIRE(taglineOverLimitEn.kind == Kind::NewBrand);
    REQUIRE(taglineOverLimitEn.taglineEn.empty());
    REQUIRE(taglineOverLimitEn.taglineVi.empty());

    const auto taglineOverLimitVi = FetchHostBrand(server, {}, {}, MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":"HNMO Host","tagline":{"en":"Hi","vi":")" + twoHundredOneViChars + R"("},"assets":[]})"},
    }));
    REQUIRE(taglineOverLimitVi.kind == Kind::NewBrand);
    REQUIRE(taglineOverLimitVi.taglineEn.empty());
    REQUIRE(taglineOverLimitVi.taglineVi.empty());

    HostBrand brand;
    brand.SetServer(server);
    REQUIRE(brand.Apply(loaded));
    REQUIRE(brand.ServerName() == fortyViChars);
    REQUIRE(brand.PickTagline(false) == "Welcome");
    REQUIRE(brand.PickTagline(true) == "Chao mung");

    const auto unchanged = FetchHostBrand(server, brand.LogoUrl(), brand.LogoSha256(), MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":"HNMO Host 2","tagline":{"en":"Hi","vi":"Chao"},"assets":[{"slot":"logo","url":"https://download.hnmo.au/brand/logo.png","sha256":")" + goodSha + R"("}]})"},
    }));
    REQUIRE(unchanged.kind == Kind::Unchanged);
    REQUIRE(brand.Apply(unchanged));
    REQUIRE(brand.ServerName() == "HNMO Host 2");
    REQUIRE(brand.LogoBytes() == kValidPng);

    // Same URL with a new sha256 must re-download the updated logo bytes.
    const std::string updatedPng = kValidPng + "-v2";
    const std::string updatedSha = Sha256Hex(updatedPng);
    const auto changedSha = FetchHostBrand(server, brand.LogoUrl(), brand.LogoSha256(), MakeFetcher({
        {server + "/api/website/brand-pack",
            R"({"enabled":true,"serverName":"HNMO Host 2","tagline":{"en":"Hi","vi":"Chao"},"assets":[{"slot":"logo","url":"https://download.hnmo.au/brand/logo.png","sha256":")" + updatedSha + R"("}]})"},
        {logoUrl, updatedPng},
    }));
    REQUIRE(changedSha.kind == Kind::NewBrand);
    REQUIRE(changedSha.logoBytes == updatedPng);
    REQUIRE(brand.Apply(changedSha));
    REQUIRE(brand.LogoBytes() == updatedPng);
    REQUIRE(brand.LogoSha256() == updatedSha);

    REQUIRE(brand.SetServer("http://127.0.0.1:8081"));
    REQUIRE(brand.ServerName().empty());
    REQUIRE(brand.LogoBytes().empty());
}
