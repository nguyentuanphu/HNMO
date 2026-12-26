#pragma once

#include "Core/Globals/_enum.h" // CLASS_TYPE

#include <cstdint>

// What strength, agility, energy, leadership and level give each class, as the server calculates it
// (server/src/Persistence/Initialization/CharacterClasses). The web has the same values in game/characterCalc.ts;
// client/web/tests/class-combat-rates.test.mjs compares the three.
namespace GameLogic::Combat
{
// Hits on monsters. Level is the total level (with the master level).
[[nodiscard]] constexpr std::int64_t BaseAttackRate(int baseClass, std::int64_t level, std::int64_t strength,
                                                    std::int64_t agility, std::int64_t leadership)
{
    switch (baseClass)
    {
    case CLASS_DARK_LORD:
        return level * 5 + agility * 3 + strength / 4 + leadership / 10;
    case CLASS_RAGEFIGHTER:
        return level * 3 + agility * 5 / 4 + strength / 6;
    default:
        return level * 5 + agility * 3 / 2 + strength / 4;
    }
}

// The agility which gives one point of defense.
[[nodiscard]] constexpr int DefenseAgilityDivisor(int baseClass)
{
    switch (baseClass)
    {
    case CLASS_KNIGHT:
    case CLASS_SUMMONER:
        return 3;
    case CLASS_DARK_LORD:
        return 7;
    case CLASS_RAGEFIGHTER:
        return 8;
    case CLASS_ELF:
        return 10;
    default: // Dark Wizard and Magic Gladiator
        return 4;
    }
}

// The energy which gives a Magic Gladiator one point of physical damage.
constexpr int kGladiatorMinDamageEnergyDivisor = 12;
constexpr int kGladiatorMaxDamageEnergyDivisor = 8;
} // namespace GameLogic::Combat
