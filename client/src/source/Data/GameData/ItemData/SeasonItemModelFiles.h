#pragma once

#include <string>
#include <string_view>
#include <vector>

// The item models only Season 9 has. The item model files (Data/Items/Models) name them as the web game serves
// them, below "Data/s9/" ("Data/s9/Item/asura.bmd", texture folder "s9/Item"). The desktop client keeps Season 9's
// files in Data_S9, which mirrors Data (Data/SeasonData/SeasonDataRoot.h): the same model is "Data/Item/asura.bmd"
// there, read from Data_S9 while a Season 9 Realm plays. Season 9 keeps some of their textures in the item folder's
// Texture folder (Data_S9/Item/Texture), which the files do not name, so it is searched after their own folders.
namespace Data::Items::SeasonModels
{
// True for a model file below "Data/s9/" (any case, either separator).
[[nodiscard]] bool IsSeasonNineModelFile(std::string_view file);

// The file as the desktop client names it: "Data/s9/Item/asura.bmd" is "Data/Item/asura.bmd"; any other file
// unchanged.
[[nodiscard]] std::string ToClientModelFile(std::string_view file);

// The texture folders as the desktop client names them: "s9/Item" is "Item", followed by "Item/Texture" for each
// moved folder; other folders unchanged. A folder is listed once.
[[nodiscard]] std::vector<std::string> ToClientTextureFolders(const std::vector<std::string>& folders);
} // namespace Data::Items::SeasonModels
