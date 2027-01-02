// What the skills ask, as the server sends it (C2 F5 7A).
#include "doctest.h"

#include "GameLogic/Skills/ServerSkillRequirements.h"

#include <vector>

using namespace GameLogic::Skills;

TEST_CASE("The server's requirements replace the old ones, also above 65,535")
{
    ServerSkillRequirements requirements;
    std::vector<std::uint8_t> packet{0xC2, 0, 45, 0xF5, 0x7A, 9, 0, 2, 0};
    for (std::uint32_t value : {3u, 4u, 70'000u, 6u})
        for (int shift = 0; shift < 32; shift += 8)
            packet.push_back(static_cast<std::uint8_t>(value >> shift));
    packet.push_back(0x51); // 337
    packet.push_back(0x01);
    packet.resize(45);

    REQUIRE(requirements.HandlePacket(packet.data(), packet.size()));
    REQUIRE(requirements.Find(9) != nullptr);
    CHECK(requirements.Find(9)->level == 2);
    CHECK(requirements.Find(9)->strength == 3);
    CHECK(requirements.Find(9)->agility == 4);
    CHECK(requirements.Find(9)->energy == 70'000);
    CHECK(requirements.Find(9)->leadership == 6);
    REQUIRE(requirements.Find(337) != nullptr);
    CHECK(requirements.Find(337)->level == 0);
    CHECK(requirements.Find(10) == nullptr);

    packet[4] = 0x62;
    CHECK_FALSE(requirements.HandlePacket(packet.data(), packet.size()));
    CHECK(requirements.Find(9) != nullptr);
    requirements.Reset();
    CHECK(requirements.Find(9) == nullptr);
}

TEST_CASE("A second C2 F5 7A packet with Level = 0 replaces the cached value")
{
    ServerSkillRequirements requirements;
    std::vector<std::uint8_t> first{0xC2, 0, 25, 0xF5, 0x7A, 9, 0, 80, 0};
    first.resize(25);
    REQUIRE(requirements.HandlePacket(first.data(), first.size()));
    REQUIRE(requirements.Find(9) != nullptr);
    CHECK(requirements.Find(9)->level == 80);

    std::vector<std::uint8_t> second{0xC2, 0, 25, 0xF5, 0x7A, 9, 0, 0, 0};
    second.resize(25);
    REQUIRE(requirements.HandlePacket(second.data(), second.size()));
    REQUIRE(requirements.Find(9) != nullptr);
    CHECK(requirements.Find(9)->level == 0);
}
