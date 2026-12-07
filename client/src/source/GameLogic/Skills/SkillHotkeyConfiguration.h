#pragma once

#include <array>
#include <cstdint>

// The skill hotkeys in the key configuration the server stores per character: each hotkey holds a
// skill number, big-endian. 0xFFFF marks a free hotkey; HNMO seeds new characters with zeros,
// which aren't a skill either, so they must not bind the hotkey to an empty skill slot.
namespace GameLogic::Skills::HotkeyConfiguration
{
inline constexpr std::uint16_t FreeHotkey = 0xFFFF;
inline constexpr int HotkeyCount = 10;
inline constexpr int BytesPerHotkey = 2;
// The whole key configuration the client sends: the skill hotkeys first, then the options, Q/W/E/R and the chat box.
inline constexpr int KeyConfigurationSize = 30;
static_assert(HotkeyCount * BytesPerHotkey <= KeyConfigurationSize);

inline constexpr std::uint16_t SkillNumber(std::uint8_t highByte, std::uint8_t lowByte)
{
    return static_cast<std::uint16_t>((highByte << 8) | lowByte);
}

// The bytes of one hotkey as SkillNumber reads them.
inline constexpr std::array<std::uint8_t, BytesPerHotkey> Encode(std::uint16_t skillNumber)
{
    return {static_cast<std::uint8_t>(skillNumber >> 8), static_cast<std::uint8_t>(skillNumber & 0xFF)};
}

inline constexpr bool IsAssigned(std::uint16_t skillNumber)
{
    return skillNumber != FreeHotkey && skillNumber != 0;
}

// The skill slot a saved hotkey binds to: the slot holding the saved skill number, else the slot holding a skill which
// replaced it (a master skill's strengthener, proficiency or mastery takes its base skill's slot, and the saved number
// may predate it). skillAt(slot) is the learned skill of a slot, parentOf(skill) the skill it replaced (its
// SKILL_ATTRIBUTE::SkillBrand for a master active skill, else 0). -1 when no slot fits.
template <typename SkillAt, typename ParentOf>
constexpr int SlotForSavedSkill(std::uint16_t saved, int slotCount, SkillAt skillAt, ParentOf parentOf)
{
    if (!IsAssigned(saved))
        return -1;
    for (int slot = 0; slot < slotCount; ++slot)
    {
        if (skillAt(slot) == saved)
            return slot;
    }
    // A chain is at most base -> strengthener -> proficiency -> mastery; the bound also stops a malformed cycle.
    constexpr int kMaxChain = 8;
    for (int slot = 0; slot < slotCount; ++slot)
    {
        int skill = skillAt(slot);
        for (int step = 0; step < kMaxChain && skill > 0; ++step)
        {
            const int parent = parentOf(skill);
            if (parent <= 0 || parent == skill)
                break;
            if (parent == saved)
                return slot;
            skill = parent;
        }
    }
    return -1;
}
} // namespace GameLogic::Skills::HotkeyConfiguration
