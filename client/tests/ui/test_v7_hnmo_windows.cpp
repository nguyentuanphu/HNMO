#include "App/stdafx.h"

#include <doctest.h>

#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "GameShop/HostWebsite.h"
#include "GameShop/InGameShop.h"
#include "RmlLayoutFixture.h"
#include "Scenes/SceneCore.h"
#include "UI/Hnmo/HnmoGroup2Windows.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"
#include "json.hpp"
#include <RmlUi/Core/Element.h>

#include <cstdlib>
#include <cstdint>
#include <string>
#include <vector>

namespace
{
std::vector<std::uint8_t> BuildVipStatePacket(std::uint32_t requestId, const std::string& json)
{
    const std::size_t total = 9u + json.size();
    std::vector<std::uint8_t> pkt(total, 0);
    pkt[0] = 0xC2;
    pkt[1] = static_cast<std::uint8_t>((total >> 8) & 0xFFu);
    pkt[2] = static_cast<std::uint8_t>(total & 0xFFu);
    pkt[3] = 0xF5;
    pkt[4] = 0x26;
    pkt[5] = static_cast<std::uint8_t>(requestId & 0xFFu);
    pkt[6] = static_cast<std::uint8_t>((requestId >> 8) & 0xFFu);
    pkt[7] = static_cast<std::uint8_t>((requestId >> 16) & 0xFFu);
    pkt[8] = static_cast<std::uint8_t>((requestId >> 24) & 0xFFu);
    std::copy(json.begin(), json.end(), pkt.begin() + 9);
    return pkt;
}
} // namespace

TEST_CASE("V7 Group 2 shared RML documents load cleanly in legacy and modern themes [ui][v7]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern"})
    {
        for (const char* docName : {"hnmo_onboarding", "hnmo_missions", "guide_window",
                                    "hnmo_world_bosses", "hnmo_top_races", "timetable_window", "lucky_number_window",
                                    "hnmo_gift_codes", "jewel_bank_window", "market_window", "escrow_window",
                                    "leftovers_window", "gift_box_window",
                                    "hnmo_community", "hnmo_guild_levels", "marriage_window",
                                    "party_options_window", "arena_window",
                                    "season_plan_window", "mount_chain_window", "ranking_window", "vip_window",
                                    "bug_report_window", "news_window", "settings_window", "add_stats_window",
                                    "topup_milestones_window"})
        {
            auto* doc = fixture.Load(theme, docName);
            REQUIRE(doc != nullptr);
            CHECK(doc->GetElementById("panel") != nullptr);
            if (std::string(docName) == "vip_window")
            {
                CHECK(doc->GetElementById("vp_btn_buy") != nullptr);
                CHECK(doc->GetElementById("vp_btn_refresh") != nullptr);
                CHECK(doc->GetElementById("vp_btn_close") != nullptr);
            }
            fixture.context->UnloadDocument(doc);
            fixture.Refresh();
        }
    }
}

TEST_CASE("CHnmoVipWindow sends nonzero RequestId, parses C2 F5 26 state at offset 9, and manages purchase/daily/reset [ui][vip]")
{
    using mu::ui::hnmo::CHnmoVipWindow;
    auto& vip = CHnmoVipWindow::Instance();
    vip.ResetSession();

    struct SentReq
    {
        std::uint32_t requestId = 0;
        std::string json;
    };
    std::vector<SentReq> sent;
    vip.SetRequestSenderForTesting([&](std::uint32_t id, const char16_t* jsonU16) {
        std::string ascii;
        if (jsonU16 != nullptr)
        {
            for (const char16_t* p = jsonU16; *p != 0; ++p)
                ascii.push_back(static_cast<char>(*p & 0x7Fu));
        }
        sent.push_back({id, std::move(ascii)});
    });

    vip.RequestState();
    REQUIRE(sent.size() == 1);
    CHECK(sent[0].requestId != 0);
    const auto reqStateJson = nlohmann::json::parse(sent[0].json);
    CHECK(reqStateJson.value("action", "") == "state");

    const std::string tokA(64, 'a');
    const std::string tokB(64, 'b');
    const std::string serverStateJson = std::string(R"({"enabled":true,"accountKey":"acc1","active":null,"legacyLevel":null,"offers":[)")
        + R"({"levelId":1,"nameEn":"Silver VIP","nameVi":"VIP Bac","days":7,"price":100,"coinType":"WCoinC","offerToken":")" + tokA + R"(","experiencePercent":120,"zenPercent":110,"dailyCoins":10,"dailyCoinType":"WCoinC"},)"
        + R"({"levelId":2,"nameEn":"Gold VIP","nameVi":"VIP Vang","days":30,"price":350,"coinType":"WCoinP","offerToken":")" + tokB + R"(","experiencePercent":150,"zenPercent":125,"dailyCoins":30,"dailyCoinType":"WCoinC"}],)"
        + R"("pending":null,"daily":{"available":false,"claimed":false},"status":null,"rule":null})";

    // Mismatched/unsolicited requestId must be ignored cleanly
    const auto wrongReply = BuildVipStatePacket(sent[0].requestId + 77u, serverStateJson);
    CHECK(vip.HandlePacket(wrongReply.data(), wrongReply.size()));
    CHECK(vip.LastAccountKey().empty());

    // Valid correlated reply updates model & offers
    const auto validReply = BuildVipStatePacket(sent[0].requestId, serverStateJson);
    REQUIRE(vip.HandlePacket(validReply.data(), validReply.size()));
    CHECK(vip.LastAccountKey() == "acc1");
    REQUIRE(vip.ModelForTesting().tiers.size() == 2);
    CHECK(vip.ModelForTesting().tiers[0].priceText == "100 W Coin (C)");
    CHECK(vip.ModelForTesting().tiers[1].priceText == "350 W Coin (P)");
    CHECK(vip.ModelForTesting().canBuy);

    // Selecting offer 1 and clicking Buy sends purchase with UUID v4 operationId <= 247 bytes
    vip.SelectOffer(1);
    vip.RequestPurchase();
    REQUIRE(sent.size() == 2);
    CHECK(sent[1].requestId != 0);
    CHECK(sent[1].requestId != sent[0].requestId);
    CHECK(sent[1].json.size() <= 247);
    const auto buyJson = nlohmann::json::parse(sent[1].json);
    CHECK(buyJson.value("action", "") == "purchase");
    CHECK(buyJson.value("levelId", 0) == 2);
    CHECK(buyJson.value("days", 0) == 30);
    CHECK(buyJson.value("offerToken", "") == tokB);
    const std::string opId = buyJson.value("operationId", "");
    CHECK(opId.size() == 36);

    // Simulate Pending answer and safe Retry reusing identical operationId
    const std::string pendingJson = std::string(R"({"enabled":true,"accountKey":"acc1","active":null,"legacyLevel":null,"offers":[)")
        + R"({"levelId":2,"nameEn":"Gold VIP","nameVi":"VIP Vang","days":30,"price":350,"coinType":"WCoinP","offerToken":")" + tokB + R"(","experiencePercent":150,"zenPercent":125,"dailyCoins":30,"dailyCoinType":"WCoinC"}],)"
        + R"("pending":{"operationId":")" + opId + R"(","levelId":2,"days":30,"offerToken":")" + tokB + R"("},"daily":{"available":false,"claimed":false},"status":"Pending","rule":null})";
    const auto pendingPkt = BuildVipStatePacket(sent[1].requestId, pendingJson);
    REQUIRE(vip.HandlePacket(pendingPkt.data(), pendingPkt.size()));
    CHECK(vip.ModelForTesting().hasPending);
    CHECK_FALSE(vip.ModelForTesting().canBuy);

    vip.RetryPendingPurchase();
    REQUIRE(sent.size() == 3);
    const auto retryJson = nlohmann::json::parse(sent[2].json);
    CHECK(retryJson.value("action", "") == "purchase");
    CHECK(retryJson.value("operationId", "") == opId);

    // Applied purchase + Daily available -> Claim Daily
    const std::string appliedJson = std::string(R"({"enabled":true,"accountKey":"acc1","active":{"levelId":2,"nameEn":"Gold VIP","nameVi":"VIP Vang","untilUtc":"2027-01-15T12:00:00Z","experiencePercent":150,"zenPercent":125,"dailyCoins":30,"dailyCoinType":"WCoinC"},"legacyLevel":null,"offers":[])")
        + R"(,"pending":null,"daily":{"available":true,"claimed":false},"status":"Applied","rule":"Ok"})";
    const auto appliedPkt = BuildVipStatePacket(sent[2].requestId, appliedJson);
    REQUIRE(vip.HandlePacket(appliedPkt.data(), appliedPkt.size()));
    CHECK(vip.ModelForTesting().hasActive);
    CHECK_FALSE(vip.ModelForTesting().hasPending);
    CHECK(vip.ModelForTesting().dailyAvailable);

    vip.RequestDaily();
    REQUIRE(sent.size() == 4);
    const auto dailyReqJson = nlohmann::json::parse(sent[3].json);
    CHECK(dailyReqJson.value("action", "") == "daily");

    const std::string claimedJson = R"({"enabled":true,"accountKey":"acc1","active":{"levelId":2,"nameEn":"Gold VIP","nameVi":"VIP Vang","untilUtc":"2027-01-15T12:00:00Z","experiencePercent":150,"zenPercent":125,"dailyCoins":30,"dailyCoinType":"WCoinC"},"legacyLevel":null,"offers":[],"pending":null,"daily":{"available":false,"claimed":true},"status":"Applied","rule":"Ok"})";
    const auto claimedPkt = BuildVipStatePacket(sent[3].requestId, claimedJson);
    REQUIRE(vip.HandlePacket(claimedPkt.data(), claimedPkt.size()));
    CHECK_FALSE(vip.ModelForTesting().busy);
    CHECK_FALSE(vip.ModelForTesting().dailyAvailable);

    // Schema-invalid reply for an in-flight requestId must clear busy so UI never deadlocks
    vip.RequestState();
    REQUIRE(sent.size() == 5);
    CHECK(vip.ModelForTesting().busy);
    const auto malformedReply = BuildVipStatePacket(sent[4].requestId, R"({"enabled":true})");
    CHECK_FALSE(vip.HandlePacket(malformedReply.data(), malformedReply.size()));
    CHECK_FALSE(vip.ModelForTesting().busy);
    vip.RequestState();
    REQUIRE(sent.size() == 6);

    // ResetSession drops pending waits so late packet from previous session is rejected
    vip.ResetSession();
    CHECK(vip.LastAccountKey().empty());
    CHECK(vip.HandlePacket(BuildVipStatePacket(sent[5].requestId, appliedJson).data(),
                           BuildVipStatePacket(sent[5].requestId, appliedJson).size()));
    CHECK(vip.LastAccountKey().empty());

    vip.SetRequestSenderForTesting({});
}

namespace
{
bool IsValidUtf8(const std::string& s)
{
    std::size_t i = 0;
    while (i < s.size())
    {
        const unsigned char b = static_cast<unsigned char>(s[i]);
        std::size_t len = 0;
        if ((b & 0x80u) == 0u) len = 1;
        else if ((b & 0xE0u) == 0xC0u) len = 2;
        else if ((b & 0xF0u) == 0xE0u) len = 3;
        else if ((b & 0xF8u) == 0xF0u) len = 4;
        else return false;

        if (i + len > s.size())
            return false;
        for (std::size_t j = 1; j < len; ++j)
        {
            if ((static_cast<unsigned char>(s[i + j]) & 0xC0u) != 0x80u)
                return false;
        }
        i += len;
    }
    return true;
}
} // namespace

TEST_CASE("CHnmoVipWindow localizes Vietnamese diacritics, unknown status, UTF-8 truncation, and timeout [ui][vip]")
{
    using mu::ui::hnmo::CHnmoVipWindow;
    auto& cfg = GameConfig::GetInstance();
    const std::wstring previousLang = cfg.GetLanguageSelection();
    struct LangGuard
    {
        std::wstring saved;
        ~LangGuard() { GameConfig::GetInstance().SetLanguageSelection(saved); }
    } langGuard{previousLang};

    auto& vip = CHnmoVipWindow::Instance();
    vip.ResetSession();
    std::vector<std::uint32_t> sentIds;
    vip.SetRequestSenderForTesting([&](std::uint32_t id, const char16_t*) { sentIds.push_back(id); });

    const std::string tok(64, 'c');
    const std::string longViName =
        "G\xC3\xB3i \xC4\x90\xE1\xBA\xB7""c Quy\xE1\xBB\x81n H\xE1\xBA\xA1ng Th\xC6\xB0\xE1\xBB\xA3ng "
        "Si\xC3\xAAu C\xE1\xBA\xA5p D\xC3\xA0i H\xE1\xBA\xA1n Nh\xE1\xBA\xA5t M\xC3\xA1y Ch\xE1\xBB\xA7";
    auto makeReplyJson = [&](const std::string& status) {
        return std::string(R"({"enabled":true,"accountKey":"acc1","active":null,"legacyLevel":null,"offers":[{"levelId":1,"nameEn":"Ultra Tier","nameVi":")")
            + longViName
            + R"(","days":30,"price":100,"coinType":"WCoinC","offerToken":")" + tok
            + R"(","experiencePercent":120,"zenPercent":110,"dailyCoins":10,"dailyCoinType":"GoblinPoints"}],)"
            + R"("pending":null,"daily":{"available":false,"claimed":false},"status":")" + status + R"(","rule":null})";
    };

    // 1. Vietnamese diacritics + UTF-8-safe tier truncation + VI unknown status localization
    cfg.SetUILocale(L"vi");
    vip.RequestState();
    REQUIRE(sentIds.size() == 1);
    const auto appliedViPkt = BuildVipStatePacket(sentIds.back(), makeReplyJson("Applied"));
    REQUIRE(vip.HandlePacket(appliedViPkt.data(), appliedViPkt.size()));
    CHECK(vip.ModelForTesting().statusText == "\xC4\x90\xC3\xA3 k\xC3\xAD""ch ho\xE1\xBA\xA1t VIP.");
    REQUIRE(vip.ModelForTesting().tiers.size() == 1);
    const std::string& viTierName = vip.ModelForTesting().tiers[0].name;
    CHECK(viTierName.size() <= 95);
    CHECK(IsValidUtf8(viTierName));
    CHECK(viTierName.find(" (30 ng\xC3\xA0y)") != std::string::npos);

    vip.RequestState();
    const auto unkViPkt = BuildVipStatePacket(sentIds.back(), makeReplyJson("FutureServerCode"));
    REQUIRE(vip.HandlePacket(unkViPkt.data(), unkViPkt.size()));
    CHECK(vip.ModelForTesting().statusText != "FutureServerCode");
    CHECK(vip.ModelForTesting().statusText == "Tr\xE1\xBA\xA1ng th\xC3\xA1i VIP kh\xC3\xB4ng x\xC3\xA1""c \xC4\x91\xE1\xBB\x8Bnh.");

    // 2. English unknown status localization
    cfg.SetUILocale(L"en");
    vip.RequestState();
    const auto unkEnPkt = BuildVipStatePacket(sentIds.back(), makeReplyJson("FutureServerCode"));
    REQUIRE(vip.HandlePacket(unkEnPkt.data(), unkEnPkt.size()));
    CHECK(vip.ModelForTesting().statusText == "Unknown VIP status.");

    // 3. In-flight request timeout clears busy state & ignores late timed-out packet
    vip.ResetSession();
    vip.RequestState();
    REQUIRE(sentIds.size() == 4);
    const std::uint32_t timedOutId = sentIds.back();
    CHECK(vip.ModelForTesting().busy);
    vip.Tick(std::chrono::steady_clock::now() + std::chrono::seconds(1));
    CHECK(vip.ModelForTesting().busy);

    vip.Tick(std::chrono::steady_clock::now() + CHnmoVipWindow::kRequestTimeout + std::chrono::seconds(1));
    CHECK_FALSE(vip.ModelForTesting().busy);
    CHECK_FALSE(vip.ModelForTesting().loading);
    CHECK(vip.ModelForTesting().hasStatus);
    CHECK(vip.ModelForTesting().statusText == "VIP request timed out. Please try again.");

    const auto latePkt = BuildVipStatePacket(timedOutId, makeReplyJson("Applied"));
    CHECK(vip.HandlePacket(latePkt.data(), latePkt.size()));
    CHECK(vip.LastAccountKey().empty());

    vip.ResetSession();
    vip.SetRequestSenderForTesting({});
}

namespace
{
class ScopedEnvOverride
{
public:
    ScopedEnvOverride(const char* name, const char* value) : m_name(name)
    {
        if (const char* current = std::getenv(name); current != nullptr)
        {
            m_hadPrevious = true;
            m_previous = current;
        }
        Apply(value);
    }

    ~ScopedEnvOverride()
    {
        Apply(m_hadPrevious ? m_previous.c_str() : nullptr);
    }

    ScopedEnvOverride(const ScopedEnvOverride&) = delete;
    ScopedEnvOverride& operator=(const ScopedEnvOverride&) = delete;

private:
    void Apply(const char* value) const
    {
#ifdef _WIN32
        _putenv_s(m_name, value != nullptr ? value : "");
#else
        if (value != nullptr)
            ::setenv(m_name, value, 1);
        else
            ::unsetenv(m_name);
#endif
    }

    const char* m_name;
    bool m_hadPrevious = false;
    std::string m_previous;
};
} // namespace

TEST_CASE("Cash shop host website endpoint honours WebHost and HNMO_WEB overrides [ui][ingameshop]")
{
    GameConfig& config = GameConfig::GetInstance();
    const wchar_t* const savedHost = szServerIpAddress;
    const std::wstring savedWebHost = config.GetWebHost();
    const int savedWebPort = config.GetWebPort();
    struct RestoreState
    {
        const wchar_t* host;
        std::wstring webHost;
        int webPort;
        ~RestoreState()
        {
            szServerIpAddress = host;
            GameConfig::GetInstance().SetWebHost(webHost);
            GameConfig::GetInstance().SetWebPort(webPort);
        }
    } restore{savedHost, savedWebHost, savedWebPort};

    SUBCASE("WebHost in GameConfig separates the cash shop website from ServerIP")
    {
        const ScopedEnvOverride envHost("HNMO_WEB_HOST", nullptr);
        const ScopedEnvOverride envScheme("HNMO_WEB_SCHEME", "https");
        const ScopedEnvOverride envPort("HNMO_WEB_PORT", nullptr);

        szServerIpAddress = L"127.0.0.1";
        config.SetWebHost(L"play.example.com");
        config.SetWebPort(8443);

        const auto settings = GameLogic::SeasonNine::BuildMetadataEndpointSettings(szServerIpAddress, config);
        CHECK(settings.host == "127.0.0.1");
        CHECK(settings.webHost == "play.example.com");
        CHECK(settings.port == 8443);

        const auto endpoint = mu::ui::window::CInGameShop::ResolveHostWebsiteEndpoint();
        REQUIRE(endpoint.ok);
        CHECK(endpoint.scheme == GameLogic::SeasonNine::WebScheme::Https);
        CHECK(endpoint.urlHost == "play.example.com");
        CHECK(endpoint.port == 8443);
        CHECK(endpoint.BaseUrl() == "https://play.example.com:8443");

        for (const char* season : {"s6", "s9", "arena", "classic"})
        {
            CHECK(GameShop::HostWebsite::PageUrl(endpoint.BaseUrl(), GameShop::HostWebsite::kTopUpPath, season) ==
                  std::string("https://play.example.com:8443/topup.html?season=") + season);
        }
    }

    SUBCASE("HNMO_WEB_* environment overrides take precedence for cash shop website calls")
    {
        const ScopedEnvOverride envHost("HNMO_WEB_HOST", "127.0.0.1");
        const ScopedEnvOverride envScheme("HNMO_WEB_SCHEME", "http");
        const ScopedEnvOverride envPort("HNMO_WEB_PORT", "18080");

        szServerIpAddress = L"10.0.0.5";
        config.SetWebHost(L"stale.example.com");
        config.SetWebPort(8443);

        const auto endpoint = mu::ui::window::CInGameShop::ResolveHostWebsiteEndpoint();
        REQUIRE(endpoint.ok);
        CHECK(endpoint.scheme == GameLogic::SeasonNine::WebScheme::Http);
        CHECK(endpoint.urlHost == "127.0.0.1");
        CHECK(endpoint.port == 18080);
        CHECK(endpoint.BaseUrl() == "http://127.0.0.1:18080");
    }
}
