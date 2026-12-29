// The values of the character window which the server sends (C1 F5 79).
#include "doctest.h"

#include "GameLogic/Character/ServerCharacterValues.h"

#include <vector>

using namespace GameLogic::Character;

namespace
{
std::vector<std::uint8_t> Packet()
{
    std::vector<std::uint8_t> packet{0xC1, 48, 0xF5, 0x79};
    for (std::uint32_t value : {70'000u, 80'000u, 3u, 4u, 5u, 6u, 7u, 8u, 9u, 10u, 11u})
        for (int shift = 0; shift < 32; shift += 8)
            packet.push_back(static_cast<std::uint8_t>(value >> shift));
    return packet;
}
}

TEST_CASE("The server's values are read in their order, also above 65,535")
{
    ServerCharacterValues values;
    CHECK(values.Current() == nullptr);
    const auto packet = Packet();
    REQUIRE(values.HandlePacket(packet.data(), packet.size()));
    REQUIRE(values.Current() != nullptr);
    CHECK(values.Current()->minimumPhysicalDamage == 70'000);
    CHECK(values.Current()->maximumPhysicalDamage == 80'000);
    CHECK(values.Current()->maximumCurseDamage == 6);
    CHECK(values.Current()->defense == 9);
    CHECK(values.Current()->defenseRatePvp == 11);

    values.Reset();
    CHECK(values.Current() == nullptr);
}

TEST_CASE("A cut or foreign message changes nothing")
{
    ServerCharacterValues values;
    auto packet = Packet();
    CHECK_FALSE(values.HandlePacket(packet.data(), packet.size() - 1));
    packet[3] = 0x78;
    CHECK_FALSE(values.HandlePacket(packet.data(), packet.size()));
    CHECK(values.Current() == nullptr);
}

TEST_CASE("The set's tenth and the Imp's part")
{
    CHECK(RateWithoutSetBonus(110) == 100);
    CHECK(RateWithoutSetBonus(0) == 0);
    CHECK(WithImp(100, true) == 130);
    CHECK(WithImp(100, false) == 100);
}
