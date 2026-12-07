#include "Data/GameData/ItemData/SeasonItemModelFiles.h"

#include <algorithm>
#include <cctype>
#include <utility>

namespace Data::Items::SeasonModels
{
namespace
{
// How the item model files name Season 9's folder below Data, and the folder below it.
constexpr std::string_view SeasonNineFolder = "s9";
constexpr std::string_view DataFolder = "Data";
// Where Season 9 keeps item textures its models' folders lack, below a moved texture folder.
constexpr std::string_view TextureSubfolder = "Texture";

bool IsSeparator(char c)
{
    return c == '/' || c == '\\';
}

bool EqualsIgnoreCase(std::string_view text, std::string_view expected)
{
    return text.size() == expected.size() &&
           std::equal(text.begin(), text.end(), expected.begin(), [](char a, char b) {
               return std::tolower(static_cast<unsigned char>(a)) == std::tolower(static_cast<unsigned char>(b));
           });
}

// The part of `path` after its leading "s9" folder, or an empty view when it does not start with one.
std::string_view BelowSeasonFolder(std::string_view path)
{
    if (path.size() <= SeasonNineFolder.size() || !IsSeparator(path[SeasonNineFolder.size()]) ||
        !EqualsIgnoreCase(path.substr(0, SeasonNineFolder.size()), SeasonNineFolder))
    {
        return {};
    }
    return path.substr(SeasonNineFolder.size() + 1);
}

// The part of `file` after its leading "Data" folder, or an empty view.
std::string_view BelowDataFolder(std::string_view file)
{
    if (file.size() <= DataFolder.size() || !IsSeparator(file[DataFolder.size()]) ||
        !EqualsIgnoreCase(file.substr(0, DataFolder.size()), DataFolder))
    {
        return {};
    }
    return file.substr(DataFolder.size() + 1);
}

void AddOnce(std::vector<std::string>& folders, std::string folder)
{
    const bool listed = std::any_of(folders.begin(), folders.end(),
                                    [&](const std::string& existing) { return EqualsIgnoreCase(existing, folder); });
    if (!listed)
    {
        folders.push_back(std::move(folder));
    }
}
} // namespace

bool IsSeasonNineModelFile(std::string_view file)
{
    return !BelowSeasonFolder(BelowDataFolder(file)).empty();
}

std::string ToClientModelFile(std::string_view file)
{
    const std::string_view rest = BelowSeasonFolder(BelowDataFolder(file));
    if (rest.empty())
    {
        return std::string(file);
    }
    return std::string(file.substr(0, DataFolder.size() + 1)) + std::string(rest);
}

std::vector<std::string> ToClientTextureFolders(const std::vector<std::string>& folders)
{
    std::vector<std::string> result;
    std::vector<std::string> textureFolders;
    for (const std::string& folder : folders)
    {
        const std::string_view rest = BelowSeasonFolder(folder);
        if (rest.empty())
        {
            AddOnce(result, folder);
            continue;
        }
        AddOnce(result, std::string(rest));
        AddOnce(textureFolders, std::string(rest) + '/' + std::string(TextureSubfolder));
    }
    for (std::string& folder : textureFolders)
    {
        AddOnce(result, std::move(folder));
    }
    return result;
}
} // namespace Data::Items::SeasonModels
