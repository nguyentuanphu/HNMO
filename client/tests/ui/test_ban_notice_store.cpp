#include "GameLogic/Login/BanNoticeStore.h"
#include "doctest.h"

#include <algorithm>
#include <cstdint>
#include <string>
#include <vector>

TEST_CASE("BanNoticeStore parses F5 29 JSON ban notice in EN and VI")
{
    auto& store = GameLogic::Login::BanNoticeStore::Instance();
    store.Clear();

    const std::string json =
        R"({"kind":"ban","reasonEn":"Macro abuse","reasonVi":"Lạm dụng macro","permanent":false,"sydneyEn":"until 2027-02-01","sydneyVi":"đến 2027-02-01"})";
    std::vector<std::uint8_t> pkt(5 + json.size() + 1, 0);
    pkt[0] = 0xC2;
    pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
    pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
    pkt[3] = 0xF5;
    pkt[4] = 0x29;
    std::copy(json.begin(), json.end(), pkt.begin() + 5);

    REQUIRE(store.SetFromPacket(pkt.data(), pkt.size(), false));
    auto en = store.ConsumeLatestUtf8();
    REQUIRE(en.has_value());
    CHECK(*en == "Access blocked (until 2027-02-01). Reason: Macro abuse");
    CHECK_FALSE(store.ConsumeLatestUtf8().has_value());

    REQUIRE(store.SetFromPacket(pkt.data(), pkt.size(), true));
    auto vi = store.ConsumeLatestUtf8();
    REQUIRE(vi.has_value());
    CHECK(*vi == "Tài khoản bị hạn chế (đến 2027-02-01). Lý do: Lạm dụng macro");
}
