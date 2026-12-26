#pragma once

// The level bands of Blood Castle and Devil Square, as the server lets players in. One place for the
// entry windows and the free tickets, so that they can't differ. Classic 0.97d has six castles and
// four squares; its last one goes up to level 350.

#include <span>

namespace GameLogic::Events
{
struct LevelBand
{
    int lowest;
    int highest;
};

enum class BandedEvent
{
    BloodCastle,
    DevilSquare
};

/// The bands from the first castle or square on, without the one for master levels.
/// @param startsHigher Magic Gladiator, Dark Lord and Rage Fighter have their own bands.
[[nodiscard]] inline std::span<const LevelBand> LevelBands(BandedEvent event, bool startsHigher, bool classic)
{
    static constexpr LevelBand castle[] = {{15, 80}, {81, 130}, {131, 180}, {181, 230}, {231, 280}, {281, 330}, {331, 400}};
    static constexpr LevelBand castleHigher[] = {{10, 60}, {61, 110}, {111, 160}, {161, 210}, {211, 260}, {261, 310}, {311, 400}};
    static constexpr LevelBand castleClassic[] = {{15, 80}, {81, 130}, {131, 180}, {181, 230}, {231, 280}, {281, 350}};
    static constexpr LevelBand castleHigherClassic[] = {{10, 60}, {61, 110}, {111, 160}, {161, 210}, {211, 260}, {261, 350}};
    static constexpr LevelBand square[] = {{15, 130}, {131, 180}, {181, 230}, {231, 280}, {281, 330}, {331, 400}};
    static constexpr LevelBand squareHigher[] = {{10, 110}, {111, 160}, {161, 210}, {211, 260}, {261, 310}, {311, 400}};
    static constexpr LevelBand squareClassic[] = {{15, 130}, {131, 180}, {181, 230}, {231, 350}};
    static constexpr LevelBand squareHigherClassic[] = {{10, 110}, {111, 160}, {161, 210}, {211, 350}};

    if (event == BandedEvent::BloodCastle)
    {
        if (classic)
            return startsHigher ? std::span<const LevelBand>(castleHigherClassic) : std::span<const LevelBand>(castleClassic);
        return startsHigher ? std::span<const LevelBand>(castleHigher) : std::span<const LevelBand>(castle);
    }

    if (classic)
        return startsHigher ? std::span<const LevelBand>(squareHigherClassic) : std::span<const LevelBand>(squareClassic);
    return startsHigher ? std::span<const LevelBand>(squareHigher) : std::span<const LevelBand>(square);
}

/// The index of the band a level is in, 0 when it is in none.
[[nodiscard]] inline int BandOfLevel(std::span<const LevelBand> bands, int level)
{
    for (int i = 0; i < static_cast<int>(bands.size()); ++i)
    {
        if (level >= bands[i].lowest && level <= bands[i].highest)
            return i;
    }

    return 0;
}
} // namespace GameLogic::Events
