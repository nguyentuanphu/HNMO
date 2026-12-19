// Tests of the skills' cool times kept by (realm, account, character, canonical skill) and server snapshots (i176 D01-D14).

#include "doctest.h"

#include "GameLogic/Skills/SkillCooldownMemory.h"

#include <array>
#include <chrono>
#include <vector>

using GameLogic::Skills::CanonicalCooldownSkill;
using GameLogic::Skills::ParseServerCooldownSnapshotPacket;
using GameLogic::Skills::RestoreSlotCooldowns;
using GameLogic::Skills::ServerCooldownEntry;
using GameLogic::Skills::SkillCooldownMemory;
using namespace std::chrono_literals;

namespace
{
const SkillCooldownMemory::Clock::time_point T0{std::chrono::seconds(1000)};
} // namespace

TEST_CASE("D01 a cast skill cools down for its delay in real time [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"testgm2Sum", 463, 10000, T0);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0) == 10000);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0 + 4s) == 6000);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0 + 9999ms) == 1);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0 + 10s) == 0);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0 + 1h) == 0);
    CHECK(memory.RemainingMs(L"testgm2Sum", 567, T0) == 0);
    memory.Record(L"testgm2Sum", 76, 0, T0);
    CHECK(memory.RemainingMs(L"testgm2Sum", 76, T0) == 0);
}

TEST_CASE("D02 empty character or non-positive delay is ignored [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"", 463, 10000, T0);
    memory.Record(L"testgm2Sum", 463, -50, T0);
    CHECK(memory.Empty());
}

TEST_CASE("D03 a relog to the same character keeps cooldown on swapped slot [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"testgm2Sum", 463, 10000, T0);

    const std::array<int, 4> skills{11, 0, 463, 214};
    std::array<int, 4> delays{5, 5, 5, 5};
    RestoreSlotCooldowns(memory, L"testgm2Sum", skills, delays, 4, T0 + 3s);
    CHECK(delays == std::array<int, 4>{0, 0, 7000, 0});
}

TEST_CASE("D04 another character on same account does not inherit cooldowns [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"testgm2Sum", 463, 10000, T0);

    const std::array<int, 3> skills{463, 567, 76};
    std::array<int, 3> delays{9000, 0, 0};
    RestoreSlotCooldowns(memory, L"testgm2Rf", skills, delays, 3, T0 + 1s);
    CHECK(delays == std::array<int, 3>{0, 0, 0});

    RestoreSlotCooldowns(memory, L"testgm2Sum", skills, delays, 3, T0 + 2s);
    CHECK(delays == std::array<int, 3>{8000, 0, 0});
}

TEST_CASE("D05 Realms are isolated even for identical character names and returning preserves old Realm [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"s6:0", L"acct1", L"Hero", 62, 10000, T0);

    CHECK(memory.RemainingMs(L"s9:0", L"acct1", L"Hero", 62, T0 + 1s) == 0);
    CHECK(memory.RemainingMs(L"s6:0", L"acct1", L"Hero", 62, T0 + 1s) == 9000);
}

TEST_CASE("D06 accounts are isolated even with same Realm and character name [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"s9:0", L"acct1", L"Hero", 62, 10000, T0);

    CHECK(memory.RemainingMs(L"s9:0", L"acct2", L"Hero", 62, T0 + 1s) == 0);
    CHECK(memory.RemainingMs(L"s9:0", L"acct1", L"Hero", 62, T0 + 1s) == 9000);
}

TEST_CASE("D07 master and base skills share canonical cooldown without colliding on zero-delay bases [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.SetScope(L"s9:0", L"acct1");
    memory.Record(L"Hero", 512, 10000, T0); // Earthshake Strengthener -> base 62
    CHECK(memory.RemainingMs(L"Hero", 62, T0 + 2s) == 8000);
    CHECK(memory.RemainingMs(L"Hero", 516, T0 + 2s) == 8000);

    CHECK(CanonicalCooldownSkill(441) == 441); // Infinity Arrow Strengthener stays separate from base
}

TEST_CASE("D08-D11 server cooldown snapshot parsing and selective replacement [gamelogic][skills][cooldown]")
{
    const std::string payload = R"({"c":[[62,7500,10000],[521,45000,60000]]})";
    const int size = static_cast<int>(5 + payload.size() + 1);
    std::vector<std::uint8_t> packet(size, 0);
    packet[0] = 0xC2;
    packet[1] = static_cast<std::uint8_t>(size >> 8);
    packet[2] = static_cast<std::uint8_t>(size & 0xFF);
    packet[3] = 0xF5;
    packet[4] = 0x62;
    std::copy(payload.begin(), payload.end(), packet.begin() + 5);

    std::vector<ServerCooldownEntry> entries;
    CHECK(ParseServerCooldownSnapshotPacket(packet.data(), size, entries));
    REQUIRE(entries.size() == 2);
    CHECK(entries[0].skill == 62);
    CHECK(entries[0].remainingMs == 7500);
    CHECK(entries[1].skill == 521);
    CHECK(entries[1].remainingMs == 45000);

    // D09 + D10: Hydrate Realm A Char 1, without wiping Realm B or Char 2
    SkillCooldownMemory memory;
    memory.Record(L"s9:0", L"acct1", L"OtherChar", 62, 5000, T0);
    memory.Record(L"s6:0", L"acct1", L"Hero", 62, 5000, T0);
    memory.Record(L"s9:0", L"acct1", L"Hero", 461, 8000, T0); // stale skill absent from snapshot

    memory.ApplyServerSnapshot(L"s9:0", L"acct1", L"Hero", entries, T0);
    CHECK(memory.RemainingMs(L"s9:0", L"acct1", L"Hero", 512, T0) == 7500);
    CHECK(memory.RemainingMs(L"s9:0", L"acct1", L"Hero", 524, T0) == 45000);
    CHECK(memory.RemainingMs(L"s9:0", L"acct1", L"Hero", 461, T0) == 0);
    CHECK(memory.RemainingMs(L"s9:0", L"acct1", L"OtherChar", 62, T0 + 1s) == 4000);
    CHECK(memory.RemainingMs(L"s6:0", L"acct1", L"Hero", 62, T0 + 1s) == 4000);

    // D11: Malformed packets rejected cleanly
    std::vector<ServerCooldownEntry> badEntries;
    const std::array<std::uint8_t, 8> wrongSub{0xC2, 0x00, 0x08, 0xF5, 0x01, '{', '}', 0};
    CHECK_FALSE(ParseServerCooldownSnapshotPacket(wrongSub.data(), 8, badEntries));
    CHECK_FALSE(ParseServerCooldownSnapshotPacket(nullptr, 0, badEntries));
}

TEST_CASE("D12-D14 scope switch preserves reconnect data and explicit RestoreSlotCooldowns fills slots [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.SetScope(L"s9:0", L"acct1");
    memory.Record(L"Hero", 425, 3000, T0);
    memory.SetScope(L"s6:0", L"acct1"); // switch away
    memory.SetScope(L"s9:0", L"acct1"); // switch back (reconnect / return)

    const std::array<int, 3> skills{425, 0, 512};
    std::array<int, 3> delays{0, 999, 999};
    RestoreSlotCooldowns(memory, L"s9:0", L"acct1", L"Hero", skills, delays, 3, T0 + 500ms);
    CHECK(delays == std::array<int, 3>{2500, 0, 0});

    memory.PruneExpired(T0 + 2s);
    CHECK_FALSE(memory.Empty());
    memory.PruneExpired(T0 + 3s);
    CHECK(memory.Empty());

    memory.Clear();
    CHECK(memory.Empty());
}
