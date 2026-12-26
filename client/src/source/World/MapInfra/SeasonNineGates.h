#pragma once

#include <algorithm>
#include <array>
#include <cstdint>

// The entrances which exist only in Season 9 and the Arena. Data/Gate.bmd is Season 6.3's and lacks them, so nobody could
// walk through them. The server's SeasonNineMapsAndGatesDataTest compares this table with its own.
namespace World::SeasonNineGates
{
struct Entrance
{
    int Number;
    std::uint8_t Map;
    std::uint8_t X1;
    std::uint8_t Y1;
    std::uint8_t X2;
    std::uint8_t Y2;
    int Target;
    std::uint8_t TargetMap;
    int Level;
};

inline constexpr std::array<Entrance, 22> Entrances{{
    {418, 91, 26, 168, 28, 172, 419, 91, 0},
    {420, 91, 115, 168, 118, 170, 421, 91, 0},
    {422, 91, 82, 204, 86, 205, 423, 91, 0},
    {424, 91, 147, 202, 148, 206, 425, 91, 0},
    {427, 92, 26, 168, 28, 172, 428, 92, 0},
    {429, 92, 115, 168, 118, 170, 430, 92, 0},
    {431, 92, 82, 204, 86, 205, 432, 92, 0},
    {433, 92, 147, 202, 148, 206, 434, 92, 0},
    {435, 91, 52, 161, 53, 163, 436, 95, 0},
    {437, 95, 17, 106, 18, 107, 438, 91, 0},
    {439, 92, 52, 161, 53, 163, 440, 96, 0},
    {441, 96, 17, 106, 18, 107, 442, 92, 0},
    {450, 91, 65, 218, 67, 219, 451, 100, 0},
    {452, 100, 19, 87, 20, 88, 453, 91, 0},
    {454, 100, 42, 80, 44, 81, 455, 100, 0},
    {456, 100, 215, 33, 217, 34, 457, 100, 0},
    {458, 100, 40, 97, 42, 98, 459, 100, 0},
    {460, 100, 108, 229, 110, 230, 461, 100, 0},
    {475, 1, 115, 231, 117, 233, 476, 1, 0},
    {477, 1, 45, 148, 47, 150, 478, 1, 0},
    {479, 1, 233, 106, 237, 108, 480, 1, 0},
    {481, 1, 244, 86, 245, 89, 482, 1, 0},
}};

[[nodiscard]] inline bool IsSeasonNineOnly(int number)
{
    return std::any_of(Entrances.begin(), Entrances.end(), [number](const Entrance& entrance) { return entrance.Number == number; });
}
} // namespace World::SeasonNineGates
