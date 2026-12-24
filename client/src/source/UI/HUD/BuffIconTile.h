#pragma once

#include "Data/GameData/BuffData/BuffDefinition.h"

#include <algorithm>
#include <string>

namespace UI::HUD
{
// Where an effect's icon lies: one of the three pictures newui_statusicon, newui_statusicon2 and
// newui_statusicon3 (sheet 1 to 3), and its tile there. A picture has 80 tiles, ten in a row.
struct BuffIconTile
{
    int sheet;
    int tile;
};

constexpr BuffIconTile IconTileOf(int buffNumber)
{
    constexpr int TilesPerSheet = 80;
    constexpr int LastSheet = 3;
    const int index = std::clamp(buffNumber - 1, 0, TilesPerSheet * LastSheet - 1);
    return {index / TilesPerSheet + 1, index % TilesPerSheet};
}

// The sprite of an effect's icon: the one its entry in Data/Buffs/Buffs.json names, else the tile of its number.
inline std::string IconSpriteOf(int buffNumber, const Data::Buffs::BuffDefinition* buff)
{
    if (buff != nullptr && !buff->icon.empty())
        return buff->icon;
    const BuffIconTile icon = IconTileOf(buffNumber);
    return "atlas" + std::to_string(icon.sheet) + "-" + std::to_string(icon.tile);
}
} // namespace UI::HUD
