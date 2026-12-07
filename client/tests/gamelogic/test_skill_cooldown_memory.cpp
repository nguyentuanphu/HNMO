// Tests of the skills' cool times kept by character and skill, so a relog or a reconnect sets the slots right.

#include "doctest.h"

#include "GameLogic/Skills/SkillCooldownMemory.h"

#include <array>
#include <chrono>

using GameLogic::Skills::RestoreSlotCooldowns;
using GameLogic::Skills::SkillCooldownMemory;
using namespace std::chrono_literals;

namespace
{
const SkillCooldownMemory::Clock::time_point T0{std::chrono::seconds(1000)};
} // namespace

TEST_CASE("a cast skill cools down for its delay in real time [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"testgm2Sum", 463, 10000, T0);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0) == 10000);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0 + 4s) == 6000);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0 + 9999ms) == 1);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0 + 10s) == 0);
    CHECK(memory.RemainingMs(L"testgm2Sum", 463, T0 + 1h) == 0);
    // A skill never cast, and a cast with no cool time, are ready.
    CHECK(memory.RemainingMs(L"testgm2Sum", 567, T0) == 0);
    memory.Record(L"testgm2Sum", 76, 0, T0);
    CHECK(memory.RemainingMs(L"testgm2Sum", 76, T0) == 0);
}

TEST_CASE("a relog to the same character keeps the cool time on the skill's new slot [gamelogic][skills][cooldown]")
{
    // i174, Season 9: the server keeps the cool times with the connection, so after a relog Blind Strengthener is
    // still cooling down. The client must keep its sweep, on the slot the new list puts the skill in.
    SkillCooldownMemory memory;
    memory.Record(L"testgm2Sum", 463, 10000, T0);

    const std::array<int, 4> skills{11, 0, 463, 214};
    std::array<int, 4> delays{5, 5, 5, 5};
    RestoreSlotCooldowns(memory, L"testgm2Sum", skills, delays, 4, T0 + 3s);
    CHECK(delays == std::array<int, 4>{0, 0, 7000, 0});
}

TEST_CASE("another character doesn't inherit the last character's cool times [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"testgm2Sum", 463, 10000, T0);

    // The slots still hold the Summoner's delays when the Rage Fighter's list arrives.
    const std::array<int, 3> skills{463, 567, 76};
    std::array<int, 3> delays{9000, 0, 0};
    RestoreSlotCooldowns(memory, L"testgm2Rf", skills, delays, 3, T0 + 1s);
    CHECK(delays == std::array<int, 3>{0, 0, 0});

    // Back on the Summoner, its own cool time is still running.
    RestoreSlotCooldowns(memory, L"testgm2Sum", skills, delays, 3, T0 + 2s);
    CHECK(delays == std::array<int, 3>{8000, 0, 0});
}

TEST_CASE("a new connection clears every cool time, as the server starts them over [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"testgm2Sum", 463, 10000, T0);
    memory.Record(L"testgm2Rf", 567, 10000, T0);
    CHECK_FALSE(memory.Empty());
    memory.Clear();
    CHECK(memory.Empty());

    const std::array<int, 2> skills{463, 567};
    std::array<int, 2> delays{9000, 9000};
    RestoreSlotCooldowns(memory, L"testgm2Sum", skills, delays, 2, T0 + 1s);
    CHECK(delays == std::array<int, 2>{0, 0});
}

TEST_CASE("a cast with no character name isn't kept [gamelogic][skills][cooldown]")
{
    SkillCooldownMemory memory;
    memory.Record(L"", 463, 10000, T0);
    CHECK(memory.Empty());
}
