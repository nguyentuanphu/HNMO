#pragma once

#include <cstddef>
#include <filesystem>
#include <memory>
#include <mutex>
#include <optional>
#include <string>
#include <string_view>
#include <unordered_map>

// The game files of a Season 9 Realm. The client reads its files from Data (Season 6.3). Next to it, Data_S9
// holds Season 9's: in the repository only the files Season 9 adds or changes (client/src/bin/Data_S9), in a
// package the Season 9 pack (package-hnmo.sh). While the client plays a Season 9 Realm, a file of the season
// folders below is read from Data_S9 when it is there and from Data otherwise, as the web game's /data/s9/
// does (web/bridge/SeasonData.cs). A Season 6.3 Realm reads Data only, with no look at Data_S9.
//
// The season folders are the maps (World<n>, Object<n>) and the monster and NPC models (Monster, NPC): the
// client loads all of them again for every map it enters (CMapManager::LoadWorld releases the world
// objects, the monsters and the NPCs first), so a map is always loaded whole from one season and nothing
// of the other season stays in use after a Realm switch. Unlike the web game, the desktop leaves out Item,
// Player, Skill, Effect, Sound and Music: it loads those once at startup (OpenBasicData), before any Realm
// is chosen, and keeps them for the whole process, so they stay Season 6.3's. Local (the texts and tables,
// such as Local/Item.bmd, read into structs of Season 6.3's layout), Interface and the files at the top of
// Data never come from Data_S9.
namespace Data::SeasonData
{
enum class Season
{
    SeasonSix,
    SeasonNine,
};

// True for a folder below Data whose files a Season 9 Realm reads from Data_S9: World<n>, Object<n>,
// Monster and NPC, in any case.
[[nodiscard]] bool IsSeasonFolder(std::wstring_view folder);

// A season's data folder, such as Data_S9, listed once on the first lookup: a file it lacks costs a
// lookup and no file system access.
class SeasonRoot
{
public:
    // `folder` is the folder on disk; `prefix` is how a found path names it ("Data_S9").
    SeasonRoot(std::filesystem::path folder, std::wstring prefix);
    SeasonRoot(const SeasonRoot&) = delete;
    SeasonRoot& operator=(const SeasonRoot&) = delete;

    // The season's copy of a file in Data, such as "Data\\World96\\EncTerrain96.map" (any case, either
    // separator): "Data_S9\\World96\\EncTerrain96.map" with the file's own spelling, or nothing when the
    // path is outside the season folders or the season has no such file.
    [[nodiscard]] std::optional<std::wstring> Find(std::wstring_view dataPath) const;

    // The number of files listed (the season folders only).
    [[nodiscard]] std::size_t Count() const;

private:
    void List() const;

    std::filesystem::path m_folder;
    std::wstring m_prefix;
    mutable std::once_flag m_listed;
    // Keyed by the path below the folder, lowercase ASCII with '/' separators; the value is that path as on
    // disk with '\\' separators.
    mutable std::unordered_map<std::wstring, std::wstring> m_files;
};

// The season of the files read from now on. CMapManager::LoadWorld sets it from the active Realm before it
// loads anything of a map. Season 6.3 by default.
void SetActiveSeason(Season season);
[[nodiscard]] Season ActiveSeason();

// The file to open for `dataPath`: the season's copy while a Season 9 Realm plays and Data_S9 has it,
// otherwise `dataPath` unchanged (always so for Season 6.3, without any file system access).
[[nodiscard]] std::wstring Resolve(std::wstring_view dataPath);

// For a file read under another name: `name` is the path the game asks for ("Data\\World96\\TileGrass01.jpg")
// and `file` the file the loader reads for it ("Data\\World96\\TileGrass01.OZJ"). Returns `name` moved to
// the season's folder ("Data_S9\\World96\\TileGrass01.jpg") when Resolve(file) is the season's copy,
// otherwise `name` unchanged.
[[nodiscard]] std::wstring ResolveNamed(std::wstring_view name, std::wstring_view file);

// True when the season's folder has its own copy of a file in Data, whatever season plays: a Season 9
// file that Data lacks (a Season 9 monster's model) is still in the client.
[[nodiscard]] bool HasSeasonCopy(std::wstring_view dataPath);

// True when `path` names a file in the season's folder (a path Resolve or ResolveNamed returned for it).
[[nodiscard]] bool IsSeasonPath(std::wstring_view path);

// The folder Resolve reads (Data_S9 in the working folder by default). For tests; it is listed again.
void SetSeasonRootFolder(const std::filesystem::path& folder);
// The listed season folder, for logging (lists it on the first call).
[[nodiscard]] std::size_t SeasonRootFileCount();
} // namespace Data::SeasonData
