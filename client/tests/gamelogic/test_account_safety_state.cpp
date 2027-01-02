// Desktop account safety state parsing (C2 F5 21) and Alt+RIGHT click toggle decisions (N127).
#include "stdafx.h"

#include "doctest.h"

#include "GameLogic/Items/AccountSafetyState.h"

#include <cstdint>
#include <string>
#include <vector>

namespace
{
using GameLogic::Items::AccountSafetyState;
using GameLogic::Items::AccountSafetyToggleDecision;

std::vector<std::uint8_t> StatePacket(const std::string& json)
{
    const std::size_t size = json.size() + 6;
    std::vector<std::uint8_t> packet{
        0xC2,
        static_cast<std::uint8_t>(size >> 8),
        static_cast<std::uint8_t>(size & 0xFF),
        0xF5,
        0x21,
    };
    packet.insert(packet.end(), json.begin(), json.end());
    packet.push_back(0);
    return packet;
}
} // namespace

TEST_CASE("account safety toggle asks for state before first snapshot")
{
    AccountSafetyState state;
    CHECK_FALSE(state.HasState());
    CHECK(state.DecideToggle(false, 12) == AccountSafetyToggleDecision::RequestState);
    CHECK(state.DecideToggle(true, 0) == AccountSafetyToggleDecision::RequestState);
}

TEST_CASE("account safety parses legacy C2 F5 21 state and decides toggles")
{
    AccountSafetyState state;
    const auto packet = StatePacket(R"({
        "v": 1,
        "enabled": true,
        "hasPin": true,
        "entered": false,
        "itemLock": { "enabled": true, "waitHours": 24 },
        "locks": [
            { "storage": "inventory", "slot": 12, "name": "Kris" },
            { "storage": "vault", "slot": 3, "name": "Dragon Armor", "unlockAt": "2027-01-03T12:00:00Z" }
        ]
    })");

    REQUIRE(state.HandleStatePacket(packet.data(), packet.size()));
    CHECK(state.HasState());
    CHECK(state.HasPin());
    CHECK_FALSE(state.PinEntered());
    CHECK(state.IsItemLockEnabled());
    CHECK(state.ItemLockWaitHours() == 24);
    CHECK(state.GraceWindowSeconds() == 0);
    CHECK(state.GraceUntil().empty());

    // Unlocked item -> LockItem
    CHECK(state.DecideToggle(false, 13) == AccountSafetyToggleDecision::SendLock);
    // Locked item with PIN -> prompt 4-digit PIN then UnlockItem
    CHECK(state.DecideToggle(false, 12) == AccountSafetyToggleDecision::PromptPinThenUnlock);
    // Locked item with pending unlockAt -> LockItem again cancels waiting unlock
    CHECK(state.DecideToggle(true, 3) == AccountSafetyToggleDecision::SendCancelUnlock);
}

TEST_CASE("account safety allows unlocking without PIN and reports feature off")
{
    AccountSafetyState state;
    const auto packet = StatePacket(R"({
        "v": 1,
        "enabled": true,
        "hasPin": false,
        "itemLock": { "enabled": false, "waitHours": 0 },
        "locks": [
            { "storage": "vault", "slot": 7, "name": "Ring of Ice" }
        ]
    })");

    REQUIRE(state.HandleStatePacket(packet.data(), packet.size()));
    CHECK(state.DecideToggle(false, 12) == AccountSafetyToggleDecision::FeatureOff);
    // Already-locked items can still be unlocked even when itemLock.enabled is false.
    CHECK(state.DecideToggle(true, 7) == AccountSafetyToggleDecision::SendUnlockNoPin);
}

TEST_CASE("account safety accepts additive grace-window fields without breaking legacy shape")
{
    AccountSafetyState state;
    const auto packet = StatePacket(R"({
        "v": 2,
        "hasPin": true,
        "entered": true,
        "graceWindowSeconds": 300,
        "pinGraceUntil": "2027-01-02T12:15:00Z",
        "itemLock": { "enabled": true, "waitHours": 12 },
        "locks": []
    })");

    REQUIRE(state.HandleStatePacket(packet.data(), packet.size()));
    CHECK(state.PinEntered());
    CHECK(state.GraceWindowSeconds() == 300);
    CHECK(state.GraceUntil() == "2027-01-02T12:15:00Z");

    state.Reset();
    CHECK_FALSE(state.HasState());
    CHECK(state.Locks().empty());
    CHECK(state.GraceWindowSeconds() == 0);
    CHECK(state.GraceUntil().empty());
}

TEST_CASE("account safety rejects invalid packets")
{
    AccountSafetyState state;
    const std::vector<std::uint8_t> wrongSubcode{0xC2, 0x00, 0x08, 0xF5, 0x22, '{', '}', 0};
    CHECK_FALSE(state.HandleStatePacket(wrongSubcode.data(), wrongSubcode.size()));
    CHECK_FALSE(state.HasState());
}
