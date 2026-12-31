#pragma once

#include <algorithm>

namespace Input::Selection
{
inline constexpr int kTerrainSize = 256;
inline constexpr float kIndoorNpcCounterTalkTiles = 5.0f;

/**
 * Clamps a world position to a valid index in the 256x256 terrain layer.
 */
inline int ClampTerrainTileIndex(float posX, float posY, float terrainScale) noexcept
{
    if (terrainScale <= 0.0f)
    {
        return 0;
    }

    const int tileX = std::clamp(static_cast<int>(posX / terrainScale), 0, kTerrainSize - 1);
    const int tileY = std::clamp(static_cast<int>(posY / terrainScale), 0, kTerrainSize - 1);
    return tileY * kTerrainSize + tileX;
}

/**
 * Matches Devias indoor roof/floor tiles (see ZzzObject.cpp and SceneManager.cpp).
 */
inline bool IsDeviasIndoorTile(int tile) noexcept
{
    return tile == 3 || tile >= 10;
}

/**
 * Returns true when the hero stands within shop-counter or doorway talk range of an NPC.
 */
inline bool IsWithinCounterTalkRange(
    float heroPosX,
    float heroPosY,
    float npcPosX,
    float npcPosY,
    float terrainScale) noexcept
{
    if (terrainScale <= 0.0f)
    {
        return true;
    }

    const float dx = npcPosX - heroPosX;
    const float dy = npcPosY - heroPosY;
    const float maxDist = kIndoorNpcCounterTalkTiles * terrainScale;
    return (dx * dx + dy * dy) <= (maxDist * maxDist);
}

/**
 * Determines whether an NPC should remain selectable despite indoor roof tiles
 * in Lorencia and Devias, allowing selection from adjacent counter/road tiles.
 */
inline bool CanSelectNpcAtPosition(
    bool isLorencia,
    bool isDevias,
    int npcTile,
    int heroTile,
    float heroPosX,
    float heroPosY,
    float npcPosX,
    float npcPosY,
    float terrainScale) noexcept
{
    if (!isLorencia && !isDevias)
    {
        return true;
    }

    const bool closeToNpc = IsWithinCounterTalkRange(heroPosX, heroPosY, npcPosX, npcPosY, terrainScale);
    if (isDevias && IsDeviasIndoorTile(npcTile))
    {
        return closeToNpc || IsDeviasIndoorTile(heroTile);
    }

    if (isLorencia && npcTile == 4)
    {
        return closeToNpc || heroTile == 4;
    }

    return true;
}
} // namespace Input::Selection
