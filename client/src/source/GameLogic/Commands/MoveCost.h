#pragma once

// The zen the move window (M) shows for a map.
//
// An outlaw (PK level 2 and up, PVP_MURDERER1 and above) can't use the window: its rows stay locked, as on the
// desktop. Such a player moves with /move, and the server takes twice the map's price into a Gens battle zone (the
// window's strife maps) and 50 times the price anywhere else (owner, 26 Nov 2026). The window shows that amount to
// an outlaw, so the price it shows is the one the server takes.
namespace GameLogic::Commands
{
inline constexpr int OutlawMoveCostInBattleZone = 2;
inline constexpr int OutlawMoveCostElsewhere = 50;

// reqZen: the map's price; battleZone: a Gens battle zone (the window's strife mark); outlaw: PK level 2 and up.
// The level a warp or a gate asks for (the server's GetEffectiveMoveLevelRequirement): Magic Gladiators, Dark Lords and
// Rage Fighters need 34 % less, but not for the level 400 maps.
[[nodiscard]] constexpr int EffectiveMoveLevel(int reqLevel, bool reducedClass)
{
    return reducedClass && reqLevel != 400 ? reqLevel * 66 / 100 : reqLevel;
}

[[nodiscard]] constexpr long long ShownMoveCost(int reqZen, bool battleZone, bool outlaw)
{
    if (!outlaw)
    {
        return reqZen;
    }

    return static_cast<long long>(reqZen) * (battleZone ? OutlawMoveCostInBattleZone : OutlawMoveCostElsewhere);
}

// The last row of the move list that Classic (0.97d) has: the rows 1 to 23 are Arena, Lorencia, Noria, Devias, Dungeon,
// Atlans, Lost Tower, Tarkan and Icarus. The later rows are maps of later versions, which a Classic server refuses
// (ClassicRules.AllowedMaps).
inline constexpr int LastClassicMoveIndex = 23;

// index: the row's number in the move list; classic: the realm is Classic.
[[nodiscard]] constexpr bool IsMoveOffered(int index, bool classic)
{
    return !classic || (index >= 1 && index <= LastClassicMoveIndex);
}
} // namespace GameLogic::Commands
