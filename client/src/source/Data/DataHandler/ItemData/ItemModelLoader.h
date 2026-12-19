#pragma once

#include "Data/DataHandler/ItemData/ItemModelProblem.h"

#include <span>
#include <string>
#include <string_view>
#include <vector>

// Opens the item models of the item model database (Data/Items/Models) into
// the model slots of their items (ToModelSlot), and loads their textures. The
// model data must be loaded first (CItemDataHandler::LoadModels).
namespace Data::Items::ModelLoader
{
// Whether a look of this name exists.
using LookExists = bool (*)(std::string_view name);

// No look exists: a check that is left out reports all names.
inline bool NoLookExists(std::string_view)
{
    return false;
}

// The looks that exist; they are drawing code (Render::Items::Styles::Exists,
// Render::Items::ItemEffects::Exists).
struct LookNames
{
    LookExists renderStyle = NoLookExists;
    LookExists itemEffect = NoLookExists;
};

// Opens the .bmd file of every item model; `lookNames` checks the names of
// the "renderStyle" and "itemEffect" values. The file of a shared model is
// opened once, by its first item; the others use the data of that slot.
void OpenModels(const LookNames& lookNames);

// Loads the textures of every item model from its texture folders (those of
// a shared model once).
void OpenTextures();

// What OpenSeasonNineModels did.
struct SeasonNineModelsReport
{
    // The items whose model only Season 9 has (SeasonModels::IsSeasonNineModelFile).
    int items = 0;
    // Of them, those whose slot has a model now (0 in Season 6.3).
    int opened = 0;
    // Their problems; they are logged, not kept for TakeProblemMessage.
    std::vector<ItemModelProblem> problems;
};

// The items whose model only Season 9 has (Data/GameData/ItemData/SeasonItemModelFiles.h): OpenModels leaves
// their slots empty in Season 6.3. While a Season 9 Realm plays (Data::SeasonData::ActiveSeason) this opens
// them from Data_S9, with their textures; in Season 6.3 it empties their slots again. Called when the season
// changes (World/MapInfra/SeasonSharedAssets.h).
SeasonNineModelsReport OpenSeasonNineModels(const LookNames& lookNames);

// Incremental Season 9 item-model reload state so switching realms can spread model/texture loads across frames.
struct SeasonNineModelLoadState
{
    std::vector<int> itemTypes;
    std::size_t nextIndex = 0;
    std::map<std::string, int, std::less<>> sharedModelsOpenedBy;
    std::size_t problemsBefore = 0;
    bool deactivate = false;
    bool prepared = false;
};

SeasonNineModelLoadState PrepareSeasonNineModels();
// Advances `state` up to `budgetMs` (always processing at least one item if unfinished).
// Returns true while more items remain; when false is returned, `outReport` receives the final summary.
bool StepSeasonNineModels(SeasonNineModelLoadState& state, const LookNames& lookNames, double budgetMs,
                          SeasonNineModelsReport* outReport = nullptr);

// The item editor moved two items, and with them their models
// (ItemModelDatabase::Swap): their model slots swap the opened data
// (CLoadData::SwapModels) and the material values of the models. Nothing
// happens before the game has its model slots.
void SwapOpenedModels(int firstItemType, int secondItemType);

// Opens the models of these items again into their model slots, with their
// textures, as the item model database has them now; the slot of an item
// without a model is emptied. Of the items of one shared model the first
// opens the file and the others share its data. For the item editor, which
// changes model files; the problems are returned, not kept for
// TakeProblemMessage. Nothing happens before the game has its model slots.
std::vector<ItemModelProblem> ReopenModels(std::span<const int> itemTypes, const LookNames& lookNames);

// Opens the part model of the slot's name (PartModelSlots.h, design L28) from its entry into the slot, and loads its
// textures; a missing entry, model file or texture is logged. `lookNames` checks its render style.
void OpenPartModel(int modelType, const LookNames& lookNames);

// The message for the player about the missing model files and textures
// that OpenModels and OpenTextures found (all problems are already in the
// log), or an empty text when there are none. Called once the item data is
// loaded, so the message can name the items.
std::string TakeProblemMessage();
} // namespace Data::Items::ModelLoader
