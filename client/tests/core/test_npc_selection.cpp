#include "doctest.h"

#include "Input/NpcSelectionRules.h"

using Input::Selection::CanSelectNpcAtPosition;
using Input::Selection::ClampTerrainTileIndex;
using Input::Selection::IsDeviasIndoorTile;
using Input::Selection::IsWithinCounterTalkRange;

TEST_CASE("Terrain tile index clamps negative and out-of-bounds world coordinates")
{
    CHECK(ClampTerrainTileIndex(-500.0f, -100.0f, 100.0f) == 0);
    CHECK(ClampTerrainTileIndex(18650.0f, 4750.0f, 100.0f) == 47 * 256 + 186);
    CHECK(ClampTerrainTileIndex(30000.0f, 30000.0f, 100.0f) == 255 * 256 + 255);
    CHECK(ClampTerrainTileIndex(100.0f, 100.0f, 0.0f) == 0);
}

TEST_CASE("Devias indoor NPCs stay selectable from adjacent counter and doorway tiles")
{
    // Zienna in Devias at (186, 47) on indoor tile 3; hero stands outside/beside counter on tile 0 or 2.
    constexpr float npcX = 18600.0f;
    constexpr float npcY = 4700.0f;

    CHECK(CanSelectNpcAtPosition(false, true, 3, 0, 18600.0f, 4400.0f, npcX, npcY, 100.0f));
    CHECK(CanSelectNpcAtPosition(false, true, 3, 2, 18300.0f, 4700.0f, npcX, npcY, 100.0f));

    // Hero stands on Devias indoor carpet/floor tiles (3, 10, 11, 12).
    CHECK(IsDeviasIndoorTile(3));
    CHECK(IsDeviasIndoorTile(10));
    CHECK(IsDeviasIndoorTile(11));
    CHECK(IsDeviasIndoorTile(12));
    CHECK(CanSelectNpcAtPosition(false, true, 3, 10, 18000.0f, 4000.0f, npcX, npcY, 100.0f));
    CHECK(CanSelectNpcAtPosition(false, true, 12, 3, 18000.0f, 4000.0f, npcX, npcY, 100.0f));
}

TEST_CASE("Devias indoor NPCs stay blocked when hero is far away outside")
{
    constexpr float npcX = 18600.0f;
    constexpr float npcY = 4700.0f;

    // 10 tiles away on snow tile 0 -> blocked through opaque roof.
    CHECK_FALSE(IsWithinCounterTalkRange(18600.0f, 3700.0f, npcX, npcY, 100.0f));
    CHECK_FALSE(CanSelectNpcAtPosition(false, true, 3, 0, 18600.0f, 3700.0f, npcX, npcY, 100.0f));
}

TEST_CASE("Devias outdoor NPCs and other maps remain selectable regardless of tile")
{
    // Devias outdoor guard/NPC on tile 1 when hero is far on tile 0.
    CHECK(CanSelectNpcAtPosition(false, true, 1, 0, 10000.0f, 10000.0f, 18600.0f, 4700.0f, 100.0f));

    // Non-Lorencia/Non-Devias maps (e.g. Noria, Elbeland, Classic/S6/S9 shared maps).
    CHECK(CanSelectNpcAtPosition(false, false, 3, 0, 1000.0f, 1000.0f, 20000.0f, 20000.0f, 100.0f));
}

TEST_CASE("Lorencia tavern indoor NPC allows close counter range and indoor floor")
{
    constexpr float npcX = 12300.0f;
    constexpr float npcY = 13500.0f;

    CHECK(CanSelectNpcAtPosition(true, false, 4, 0, 12300.0f, 13200.0f, npcX, npcY, 100.0f));
    CHECK(CanSelectNpcAtPosition(true, false, 4, 4, 11000.0f, 12000.0f, npcX, npcY, 100.0f));
    CHECK_FALSE(CanSelectNpcAtPosition(true, false, 4, 0, 11000.0f, 12000.0f, npcX, npcY, 100.0f));
}
