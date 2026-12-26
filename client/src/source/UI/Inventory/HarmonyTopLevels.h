#pragma once

// The Jewel of Harmony options at the item levels 14 and 15. The game's file ends at level 13; these are the values of the
// server (HarmonyLevels14And15UpdatePlugIn), parts of one as percent. A test compares both.
struct HarmonyTopLevels
{
    int Level14, Level15;
};

// Weapons (options 1 to 10), staffs (1 to 8), armour (1 to 8).
inline constexpr HarmonyTopLevels kHarmonyTopLevels[3][10] = {
    {{23, 26}, {32, 35}, {43, 46}, {43, 46}, {22, 25}, {33, 36}, {24, 26}, {16, 18}, {11, 12}, {12, 14}},
    {{33, 35}, {43, 46}, {43, 46}, {33, 36}, {30, 32}, {15, 17}, {15, 16}, {17, 19}},
    {{28, 31}, {28, 31}, {32, 34}, {9, 10}, {6, 7}, {10, 12}, {8, 9}, {6, 7}},
};
