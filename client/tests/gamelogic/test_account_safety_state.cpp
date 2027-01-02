// Desktop account safety state parsing (C2 F5 21), safe JSON typing, instantUntil window,
// confirmation decisions, pending toggle replay, prompt event, and tooltip lines (N127).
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
using GameLogic::Items::AccountSafetyTooltipColor;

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

TEST_CASE("account safety queues pending toggle before first snapshot and replays after state arrives")
{
    AccountSafetyState state;
    CHECK_FALSE(state.HasState());
    CHECK(state.DecideToggle(false, 12) == AccountSafetyToggleDecision::RequestState);
    CHECK(state.DecideToggle(true, 0) == AccountSafetyToggleDecision::RequestState);

    state.QueuePendingToggle(true, 7);
    REQUIRE(state.HasPendingToggle());

    const auto packet = StatePacket(R"({
        "v": 1,
        "enabled": true,
        "hasPin": true,
        "entered": false,
        "itemLock": { "enabled": true, "waitHours": 24 },
        "locks": []
    })");
    REQUIRE(state.HandleStatePacket(packet.data(), packet.size()));

    const auto pending = state.TakePendingToggle();
    REQUIRE(pending.has_value());
    CHECK(pending->vault);
    CHECK(pending->slot == 7);
    CHECK_FALSE(state.HasPendingToggle());
    CHECK_FALSE(state.TakePendingToggle().has_value());

    CHECK(state.DecideToggle(pending->vault, pending->slot) == AccountSafetyToggleDecision::ConfirmLock);
}

TEST_CASE("account safety safely handles wrong JSON field types without throwing")
{
    AccountSafetyState state;
    const auto packet = StatePacket(R"({
        "v": "1",
        "hasPin": "yes",
        "entered": 123,
        "itemLock": { "enabled": "true", "waitHours": "24" },
        "locks": [
            { "storage": "inventory", "slot": "12", "name": 999, "instantUntil": 12345 },
            { "storage": "vault", "slot": 4, "name": "Kris", "unlockAt": false, "unlockAtText": 123, "unlockAtTextVi": false, "instantUntil": null },
            "bad-entry"
        ],
        "gifts": [
            { "storage": "vault", "slot": 4, "bound": "yes", "funClone": 1 }
        ],
        "event": { "type": 42, "triesLeft": "3" }
    })");

    REQUIRE(state.HandleStatePacket(packet.data(), packet.size()));
    CHECK(state.HasState());
    CHECK_FALSE(state.HasPin());
    CHECK_FALSE(state.PinEntered());
    CHECK_FALSE(state.IsItemLockEnabled());
    CHECK(state.ItemLockWaitHours() == 0);
    REQUIRE(state.Locks().size() == 1);
    CHECK(state.Locks()[0].slot == 4);
    CHECK(state.Locks()[0].name == "Kris");
    CHECK(state.Locks()[0].unlockAt.empty());
    CHECK(state.Locks()[0].unlockAtText.empty());
    CHECK(state.Locks()[0].unlockAtTextVi.empty());
    CHECK(state.Locks()[0].instantUntil.empty());
    REQUIRE(state.Gifts().size() == 1);
    CHECK_FALSE(state.Gifts()[0].bound);
    CHECK_FALSE(state.Gifts()[0].funClone);
    CHECK_FALSE(state.ConsumePromptEvent());
}

TEST_CASE("account safety parses C2 F5 21 state and requires confirmation for lock and cancel-unlock")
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

    // Unlocked item -> confirm with item name + waitHours before sending LockItem
    CHECK(state.DecideToggle(false, 13) == AccountSafetyToggleDecision::ConfirmLock);
    // Locked item with PIN -> prompt 4-digit PIN then UnlockItem
    CHECK(state.DecideToggle(false, 12) == AccountSafetyToggleDecision::PromptPinThenUnlock);
    // Locked item with pending unlockAt -> confirm "Keep waiting" / "Cancel unlocking" before LockItem
    CHECK(state.DecideToggle(true, 3) == AccountSafetyToggleDecision::ConfirmCancelUnlock);
}

TEST_CASE("account safety handles instantUntil within and past first 10 minutes")
{
    const auto nowOpt = AccountSafetyState::ParseUtcIsoSeconds("2027-01-02T12:05:00Z");
    const auto afterOpt = AccountSafetyState::ParseUtcIsoSeconds("2027-01-02T12:15:00Z");
    REQUIRE(nowOpt.has_value());
    REQUIRE(afterOpt.has_value());

    AccountSafetyState withPin;
    const auto pinPacket = StatePacket(R"({
        "v": 1,
        "hasPin": true,
        "itemLock": { "enabled": true, "waitHours": 24 },
        "locks": [
            { "storage": "inventory", "slot": 12, "name": "Kris", "instantUntil": "2027-01-02T12:10:00Z" },
            { "storage": "vault", "slot": 3, "name": "Shield", "unlockAt": "2027-01-03T12:00:00Z", "instantUntil": "2027-01-02T12:10:00Z" }
        ]
    })");
    REQUIRE(withPin.HandleStatePacket(pinPacket.data(), pinPacket.size()));
    CHECK(withPin.DecideToggle(false, 12, *nowOpt) == AccountSafetyToggleDecision::PromptPinThenUnlockInstant);
    CHECK(withPin.DecideToggle(false, 12, *afterOpt) == AccountSafetyToggleDecision::PromptPinThenUnlock);
    // unlockAt takes precedence over instantUntil.
    CHECK(withPin.DecideToggle(true, 3, *nowOpt) == AccountSafetyToggleDecision::ConfirmCancelUnlock);

    AccountSafetyState noPin;
    const auto noPinPacket = StatePacket(R"({
        "v": 1,
        "hasPin": false,
        "itemLock": { "enabled": true, "waitHours": 24 },
        "locks": [
            { "storage": "inventory", "slot": 12, "name": "Kris", "instantUntil": "2027-01-02T12:10:00Z" }
        ]
    })");
    REQUIRE(noPin.HandleStatePacket(noPinPacket.data(), noPinPacket.size()));
    CHECK(noPin.DecideToggle(false, 12, *nowOpt) == AccountSafetyToggleDecision::SendUnlockInstantNoPin);
    CHECK(noPin.DecideToggle(false, 12, *afterOpt) == AccountSafetyToggleDecision::SendUnlockNoPin);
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

TEST_CASE("account safety builds tooltip lines for locks and gift marks and consumes prompt event")
{
    AccountSafetyState state;
    const auto packet = StatePacket(R"({
        "v": 1,
        "hasPin": true,
        "entered": false,
        "itemLock": { "enabled": true, "waitHours": 24 },
        "locks": [
            { "storage": "vault", "slot": 3, "name": "Dragon Armor", "unlockAt": "2027-01-03T12:00:00Z", "unlockAtText": "Sun, 3 Jan, 23:00", "unlockAtTextVi": "Chủ nhật, 3/1, 23:00" },
            { "storage": "vault", "slot": 5, "name": "Bronze Shield", "unlockAt": "2027-04-03T16:00:00Z" },
            { "storage": "vault", "slot": 6, "name": "Leather Boots", "unlockAt": "2027-04-03T16:00:00Z", "unlockAtText": "Sat, 3 Apr, 23:00" },
            { "storage": "vault", "slot": 7, "name": "Pad Gloves", "unlockAt": "2027-04-03T16:00:00Z", "unlockAtTextVi": "Thứ bảy, 3/4, 23:00" }
        ],
        "gifts": [
            { "storage": "vault", "slot": 3, "bound": true, "funClone": true },
            { "storage": "inventory", "slot": 12, "bound": false }
        ],
        "event": { "type": "prompt", "action": "trade" }
    })");

    REQUIRE(state.HandleStatePacket(packet.data(), packet.size()));
    CHECK(state.ConsumePromptEvent());
    CHECK_FALSE(state.ConsumePromptEvent());

    const auto vaultLines = state.BuildTooltipLines(true, 3, false);
    // spacer, [Fun/Clone], Gift (bound), spacer, Locked (account safety), Unlocks at ...
    REQUIRE(vaultLines.size() == 6);
    CHECK(vaultLines[0].spacer);
    CHECK(vaultLines[1].text == L"[Fun/Clone]");
    CHECK(vaultLines[1].color == AccountSafetyTooltipColor::Aqua);
    CHECK(vaultLines[2].text == L"Gift (bound)");
    CHECK(vaultLines[2].color == AccountSafetyTooltipColor::Yellow);
    CHECK(vaultLines[3].spacer);
    CHECK(vaultLines[4].text == L"Locked (account safety)");
    CHECK(vaultLines[4].color == AccountSafetyTooltipColor::Red);
    CHECK(vaultLines[5].text == L"Unlocks at Sun, 3 Jan, 23:00 (server time)");
    CHECK(vaultLines[5].color == AccountSafetyTooltipColor::Yellow);

    const auto viLines = state.BuildTooltipLines(true, 3, true);
    REQUIRE(viLines.size() == 6);
    CHECK(viLines[5].text == L"M\x1EDF kh\x00F3a l\x00FAc Ch\x1EE7 nh\x1EADt, 3/1, 23:00 (gi\x1EDD server)");

    // Fallback when unlockAtTextVi is empty: VI uses unlockAtText.
    const auto viFallbackToEnText = state.BuildTooltipLines(true, 6, true);
    REQUIRE(viFallbackToEnText.size() == 3);
    CHECK(viFallbackToEnText[2].text == L"M\x1EDF kh\x00F3a l\x00FAc Sat, 3 Apr, 23:00 (gi\x1EDD server)");

    // When unlockAtText is empty and only unlockAtTextVi is set: VI uses unlockAtTextVi, EN falls back to UTC.
    const auto viOnlyText = state.BuildTooltipLines(true, 7, true);
    REQUIRE(viOnlyText.size() == 3);
    CHECK(viOnlyText[2].text == L"M\x1EDF kh\x00F3a l\x00FAc Th\x1EE9 b\x1EA3y, 3/4, 23:00 (gi\x1EDD server)");

    const auto enFallbackWhenOnlyVi = state.BuildTooltipLines(true, 7, false);
    REQUIRE(enFallbackWhenOnlyVi.size() == 3);
    CHECK(enFallbackWhenOnlyVi[2].text == L"Unlocks at 2027-04-03 16:00 (UTC)");

    // Fallback to UTC display when older server replies omit unlockAtText.
    const auto fallbackEn = state.BuildTooltipLines(true, 5, false);
    REQUIRE(fallbackEn.size() == 3);
    CHECK(fallbackEn[2].text == L"Unlocks at 2027-04-03 16:00 (UTC)");
    CHECK(fallbackEn[2].color == AccountSafetyTooltipColor::Yellow);

    const auto fallbackVi = state.BuildTooltipLines(true, 5, true);
    REQUIRE(fallbackVi.size() == 3);
    CHECK(fallbackVi[2].text == L"M\x1EDF kh\x00F3a l\x00FAc 2027-04-03 16:00 (UTC)");

    const auto invLines = state.BuildTooltipLines(false, 12, false);
    REQUIRE(invLines.size() == 2);
    CHECK(invLines[0].spacer);
    CHECK(invLines[1].text == L"Gift");
    CHECK(invLines[1].color == AccountSafetyTooltipColor::Aqua);

    state.Reset();
    CHECK_FALSE(state.HasState());
    CHECK(state.Locks().empty());
    CHECK(state.Gifts().empty());
    CHECK_FALSE(state.HasPendingToggle());
    CHECK_FALSE(state.ConsumePromptEvent());
}

TEST_CASE("account safety rejects invalid packets")
{
    AccountSafetyState state;
    const std::vector<std::uint8_t> wrongSubcode{0xC2, 0x00, 0x08, 0xF5, 0x22, '{', '}', 0};
    CHECK_FALSE(state.HandleStatePacket(wrongSubcode.data(), wrongSubcode.size()));
    CHECK_FALSE(state.HasState());
}
