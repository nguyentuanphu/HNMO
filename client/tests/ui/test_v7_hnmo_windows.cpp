#include "App/stdafx.h"

#include <doctest.h>

#include "Core/Utilities/StringUtils.h"
#include "RmlLayoutFixture.h"
#include "UI/Hnmo/HnmoGroup2Windows.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"
#include "json.hpp"
#include <RmlUi/Core/Element.h>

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
                                    "season_plan_window", "mount_chain_window", "vip_window",
                                    "bug_report_window", "news_window", "settings_window"})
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
