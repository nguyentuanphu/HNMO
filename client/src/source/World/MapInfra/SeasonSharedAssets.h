#pragma once

#include <cstddef>
#include <cstdint>

// The shared game files of a season: the item, player and skill models, the effect and item textures, the
// sounds and the music (Data/SeasonData/SeasonDataRoot.h, the shared folders). The client loads them once at
// startup (OpenBasicData), in Season 6.3, and keeps them for the whole process. When the season changes
// (a Realm switch, CMapManager::LoadWorld before anything of the map loads), Reload opens again, in place,
// what it loaded of them that the other season has its own copy of: the same model slots and texture
// numbers, so the hero, the items and the effects on screen draw the active season's files at once, and
// Season 6.3's again after a switch back. Files only one season has are not touched: Data_S9's own files
// (the Season 9 skills and effects) are loaded where the game asks for them. The items whose model only
// Season 9 has are opened into their slots on entering Season 9 and emptied again on leaving it
// (Data::Items::ModelLoader::OpenSeasonNineModels).
//
// The tables (Local/*.bmd, the item and skill lists) stay Season 6.3's: the game reads them into structs of
// Season 6.3's layout, and the models keep the slots those tables give them.
namespace World::SeasonSharedAssets
{
struct ReloadReport
{
    int models = 0;
    // Models whose other-season file was not taken: it has fewer animations than the startup's file (the
    // code plays them by number), or it does not open.
    int modelsKept = 0;
    // Items whose model only Season 9 has, opened from Data_S9 (0 in Season 6.3).
    int seasonNineItems = 0;
    int textures = 0;
    int sounds = 0;
    double seconds = 0.0;
    // The process's working set and the texture memory before and after, in bytes (0 where unknown).
    std::uint64_t workingSetBefore = 0;
    std::uint64_t workingSetAfter = 0;
    std::uint64_t textureBytesBefore = 0;
    std::uint64_t textureBytesAfter = 0;
};

// Opens again what the active season names otherwise (call it after Data::SeasonData::SetActiveSeason), and
// logs what it did and what it cost.
ReloadReport Reload();

// Incremental alternative to Reload(): starts and advances across frames up to `budgetMs` per call.
// StepAsyncReload returns true while work remains; once false, `outReport` (if non-null) gets the summary.
void BeginAsyncReload();
bool StepAsyncReload(double budgetMs = 12.0, ReloadReport* outReport = nullptr);
bool IsAsyncReloadActive();

// Whether the model slot is one Reload may open again: not a map object, monster or NPC slot (those are
// loaded again for every map).
[[nodiscard]] bool IsSharedModelSlot(int slot);
} // namespace World::SeasonSharedAssets
