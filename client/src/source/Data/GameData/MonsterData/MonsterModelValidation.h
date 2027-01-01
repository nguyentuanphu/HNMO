#pragma once

#include "Data/GameData/ItemData/ItemDataIssue.h"
#include "Data/GameData/MonsterData/MonsterModelDefinition.h"

#include <span>
#include <string>
#include <vector>

namespace Data::Monsters
{
// Checks the names in the models, which the reader takes as they are: fatal,
// a bitmap slot that is not one, a part slot that is not an NPC slot, and a
// part effect that the effect catalogue does not have (it must be loaded); an
// error, a model of CodeModelTimers without the timer the game's code asks
// for (the game runs without what it does). `source` names the file in the
// problems.
void ValidateMonsterModelNames(std::span<const MonsterModelDefinition> models, const std::string& source,
                               std::vector<Items::ItemDataIssue>& issues);

// Whether a path of the model list, a file or a folder, is in the client
// folder (the working folder), found as the game finds it.
bool IsInClientFolder(const std::string& path, bool folder = false);

// The same for a sound of the data files: the release has its .wav files as .ogg, which the game plays instead
// (ResolveSoundEffectPath in Core/Platform/Audio/MiniAudioBackend.cpp).
bool IsSoundInClientFolder(const std::string& path);

// Whether a model file is in the client: in the client folder, or in Data_S9 for a model only a Season 9
// Realm has (its Season 9 monsters, Data/SeasonData/SeasonDataRoot.h).
bool IsModelFileInClient(const std::string& path);

// Warns about each model and part file that is not in the client (IsModelFileInClient): the model stays without a body.
void ValidateMonsterModelFiles(std::span<const MonsterModelDefinition> models, const std::string& source,
                               std::vector<Items::ItemDataIssue>& issues);
} // namespace Data::Monsters
