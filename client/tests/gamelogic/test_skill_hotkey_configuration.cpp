// Tests of the skill hotkeys in the key configuration the server stores per character.

#include "doctest.h"

#include "GameLogic/Skills/SkillHotkeyConfiguration.h"

#include <cstdint>

namespace Hotkeys = GameLogic::Skills::HotkeyConfiguration;

TEST_CASE("skill hotkey numbers are stored big-endian")
{
    CHECK(Hotkeys::SkillNumber(0x00, 0x18) == 24);
    CHECK(Hotkeys::SkillNumber(0x01, 0x2C) == 300);
    CHECK(Hotkeys::SkillNumber(0xFF, 0xFF) == Hotkeys::FreeHotkey);
}

TEST_CASE("an encoded skill hotkey reads back as the same skill number")
{
    for (const std::uint16_t skillNumber :
         {std::uint16_t{0}, std::uint16_t{24}, std::uint16_t{300}, Hotkeys::FreeHotkey})
    {
        const auto bytes = Hotkeys::Encode(skillNumber);
        CHECK(Hotkeys::SkillNumber(bytes[0], bytes[1]) == skillNumber);
    }
    CHECK(Hotkeys::Encode(300) == std::array<std::uint8_t, Hotkeys::BytesPerHotkey>{0x01, 0x2C});
}

TEST_CASE("free and zeroed skill hotkeys are not assigned")
{
    CHECK_FALSE(Hotkeys::IsAssigned(Hotkeys::FreeHotkey));
    CHECK_FALSE(Hotkeys::IsAssigned(0));
    CHECK(Hotkeys::IsAssigned(1));
    CHECK(Hotkeys::IsAssigned(24));
    CHECK(Hotkeys::IsAssigned(300));
}

namespace
{
// Slots 0..3: Blind Strengthener (463, replacing 461), Iron Defense (521), Earthshake Mastery (516 -> 512 -> 62), empty.
constexpr int kSlots[] = {463, 521, 516, 0};
constexpr int SkillAt(int slot) { return kSlots[slot]; }
constexpr int ParentOf(int skill)
{
    switch (skill)
    {
    case 463: return 461;
    case 524: return 521;
    case 516: return 512;
    case 512: return 62;
    default: return 0;
    }
}
} // namespace

TEST_CASE("a saved hotkey binds to the slot holding that skill")
{
    CHECK(Hotkeys::SlotForSavedSkill(521, 4, SkillAt, ParentOf) == 1);
    CHECK(Hotkeys::SlotForSavedSkill(463, 4, SkillAt, ParentOf) == 0);
}

TEST_CASE("a hotkey saved on a base skill follows its strengthener after a relog")
{
    // The options were saved before the strengthener took the base skill's slot.
    CHECK(Hotkeys::SlotForSavedSkill(461, 4, SkillAt, ParentOf) == 0);
    // Two steps up a chain: Earthshake -> Strengthener -> Mastery.
    CHECK(Hotkeys::SlotForSavedSkill(62, 4, SkillAt, ParentOf) == 2);
    CHECK(Hotkeys::SlotForSavedSkill(512, 4, SkillAt, ParentOf) == 2);
}

TEST_CASE("a hotkey whose skill and successors aren't learned stays free")
{
    CHECK(Hotkeys::SlotForSavedSkill(565, 4, SkillAt, ParentOf) == -1);
    CHECK(Hotkeys::SlotForSavedSkill(524, 4, SkillAt, ParentOf) == -1); // a strengthener never binds to its base skill
    CHECK(Hotkeys::SlotForSavedSkill(Hotkeys::FreeHotkey, 4, SkillAt, ParentOf) == -1);
    CHECK(Hotkeys::SlotForSavedSkill(0, 4, SkillAt, ParentOf) == -1);
}

TEST_CASE("a malformed cycle in the skill data does not hang the hotkey lookup")
{
    constexpr auto cyclicParent = [](int skill) { return skill == 700 ? 701 : (skill == 701 ? 700 : 0); };
    constexpr auto oneSlot = [](int) { return 700; };
    CHECK(Hotkeys::SlotForSavedSkill(999, 1, oneSlot, cyclicParent) == -1);
}
