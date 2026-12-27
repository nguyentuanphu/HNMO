// The stack sizes which the server announces (C2 F5 51) and what the bag does with them.
#include "stdafx.h"

#include "doctest.h"

#include "GameLogic/Items/ItemStackLimits.h"

#include <cstdint>
#include <string>
#include <vector>

namespace
{
constexpr int Item(int group, int number) { return group * 512 + number; }

std::vector<std::uint8_t> Packet(const std::string& json)
{
    const std::size_t size = json.size() + 6;
    std::vector<std::uint8_t> packet{0xC2, static_cast<std::uint8_t>(size >> 8), static_cast<std::uint8_t>(size & 0xFF),
                                     0xF5, 0x51};
    packet.insert(packet.end(), json.begin(), json.end());
    packet.push_back(0);
    return packet;
}

GameLogic::Items::ItemStackLimits Read(const std::string& json)
{
    GameLogic::Items::ItemStackLimits limits;
    const auto packet = Packet(json);
    REQUIRE(limits.HandlePacket(packet.data(), packet.size()));
    return limits;
}

const std::string Kinds = R"({"enabled":true,"kinds":[
    {"key":"potions","unlocked":true,"limit":255,"items":["14:0-10"]},
    {"key":"tickets","unlocked":true,"limit":20,"items":["13:16-18"," 14 : 19 "]},
    {"key":"jewels","unlocked":false,"limit":255,"items":["14:13-14"]}]})";
} // namespace

TEST_CASE("potions and tickets stack up to the server's limit")
{
    const auto limits = Read(Kinds);
    CHECK(limits.LimitFor(Item(14, 3)) == 255);
    CHECK(limits.CanStack(Item(14, 3), 0, Item(14, 3), 0, 3) == true);
    CHECK(limits.CanStack(Item(14, 3), 0, Item(14, 3), 0, 254) == true);
    CHECK(limits.CanStack(Item(14, 3), 0, Item(14, 3), 0, 255) == false);
    CHECK(limits.CanStack(Item(13, 18), 4, Item(13, 18), 4, 19) == true);
    CHECK(limits.CanStack(Item(13, 18), 4, Item(13, 18), 4, 20) == false);
    CHECK(limits.LimitFor(Item(14, 19)) == 20);
}

TEST_CASE("another level or another item doesn't stack")
{
    const auto limits = Read(Kinds);
    CHECK(limits.CanStack(Item(13, 18), 4, Item(13, 18), 5, 1) == false);
    CHECK(limits.CanStack(Item(13, 17), 4, Item(13, 18), 4, 1) == false);
}

TEST_CASE("a locked kind keeps the item's own limit and still shows its pieces")
{
    const auto limits = Read(Kinds);
    CHECK_FALSE(limits.LimitFor(Item(14, 13)).has_value());
    CHECK_FALSE(limits.CanStack(Item(14, 13), 0, Item(14, 13), 0, 1).has_value());
    CHECK(limits.CountsPieces(Item(14, 13)));
    CHECK_FALSE(limits.CountsPieces(Item(14, 100)));
}

TEST_CASE("switched off, forgotten or broken answers")
{
    auto limits = Read(Kinds);
    const std::string broken = "{\"enabled\":tr";
    const auto packet = Packet(broken);
    CHECK_FALSE(limits.HandlePacket(packet.data(), packet.size()));
    CHECK(limits.LimitFor(Item(14, 3)) == 255);
    CHECK_FALSE(limits.HandlePacket(packet.data(), 5));

    const auto off = Packet(R"({"enabled":false})");
    CHECK(limits.HandlePacket(off.data(), off.size()));
    CHECK_FALSE(limits.LimitFor(Item(14, 3)).has_value());

    limits = Read(Kinds);
    limits.Reset();
    CHECK_FALSE(limits.CountsPieces(Item(14, 3)));
}

TEST_CASE("ranges which aren't items are left out")
{
    const auto limits = Read(R"({"enabled":true,"kinds":[{"unlocked":true,"limit":999,
        "items":["14:5-","x","99:1","14:600","-1:2",7,"14:9"]},{"unlocked":true},5]})");
    CHECK(limits.LimitFor(Item(14, 9)) == 255);
    CHECK_FALSE(limits.CountsPieces(Item(14, 600)));
}

TEST_CASE("the unlock menu gets every kind with its price, and the server's answer once")
{
    auto limits = Read(R"({"enabled":true,"coinType":"WCoinC","balance":1200,"message":"Unlocked","kinds":[
        {"key":"potions","name":"Potions","free":true,"unlocked":true,"limit":255,"price":0,"items":["14:0-10"]},
        {"key":"jewels","name":"Jewels","free":false,"unlocked":false,"limit":255,"price":500,"items":["14:13-14"]}]})");
    REQUIRE(limits.Kinds().size() == 2);
    CHECK(limits.Kinds()[0].free);
    CHECK(limits.Kinds()[0].unlocked);
    CHECK(limits.Kinds()[1].key == "jewels");
    CHECK(limits.Kinds()[1].name == "Jewels");
    CHECK(limits.Kinds()[1].price == 500);
    CHECK_FALSE(limits.Kinds()[1].unlocked);
    CHECK_FALSE(limits.Kinds()[1].free);
    CHECK(limits.CoinType() == "WCoinC");
    CHECK(limits.Balance() == 1200);
    CHECK(limits.TakeMessage() == "Unlocked");
    CHECK(limits.TakeMessage().empty());
}

TEST_CASE("switched off, there is nothing to unlock and the message still comes")
{
    auto limits = Read(R"({"enabled":false,"message":"Off","kinds":[{"key":"jewels","items":["14:13"]}]})");
    CHECK(limits.Kinds().empty());
    CHECK(limits.TakeMessage() == "Off");
    limits.Reset();
    CHECK(limits.CoinType().empty());
}
