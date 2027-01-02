#pragma once

#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <filesystem>
#include <memory>
#include <mutex>
#include <optional>
#include <string>
#include <string_view>
#include <unordered_map>
#include <vector>

// The game files of a Season 9 Realm. The client reads its files from Data (Season 6.3). Next to it, Data_S9
// holds Season 9's: in the repository only the files Season 9 adds or changes (client/src/bin/Data_S9), in a
// package the Season 9 pack (package-hnmo.sh). While the client plays a Season 9 Realm, a file of the season
// folders below is read from Data_S9 when it is there and from Data otherwise, as the web game's /data/s9/
// does (web/bridge/SeasonData.cs). A Season 6.3 Realm reads Data only, with no look at Data_S9.
//
// The season folders are the maps (World<n>, Object<n>) and the monster and NPC models (Monster, NPC), which
// the client loads again for every map it enters (CMapManager::LoadWorld releases the world objects, the
// monsters and the NPCs first), and, as in the web game, the shared folders Item, Player, Skill, Effect,
// Sound and Music. The client loads the shared ones once at startup (OpenBasicData), in Season 6.3, and
// opens again in place what it loaded of them that the other season has its own copy of when the season
// changes (World/MapInfra/SeasonSharedAssets.h), so nothing of the other season stays in use after a Realm
// switch. Local (the texts and tables, such as Local/Item.bmd, read into structs of Season 6.3's layout),
// Interface and the files at the top of Data never come from Data_S9.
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

// True for a folder the client loads once at startup and keeps (Item, Player, Skill, Effect, Sound, Music):
// a season change opens again what it has of them that the other season has its own copy of.
[[nodiscard]] bool IsSharedFolder(std::wstring_view folder);
// True for a file of a shared folder, below Data or Data_S9 ("Data\Item\Sword01.bmd").
[[nodiscard]] bool IsSharedPath(std::wstring_view dataPath);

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

// `path` named as in Data: "Data_S9\Item\x.jpg" is "Data\Item\x.jpg"; any other path unchanged.
[[nodiscard]] std::wstring ToDataPath(std::wstring_view path);

// True when `path` names a file in the season's folder (a path Resolve or ResolveNamed returned for it).
[[nodiscard]] bool IsSeasonPath(std::wstring_view path);

// The folder Resolve reads (Data_S9 in the working folder by default). For tests; it is listed again.
void SetSeasonRootFolder(const std::filesystem::path& folder);
// The listed season folder, for logging (lists it on the first call).
[[nodiscard]] std::size_t SeasonRootFileCount();

// Loads and verifies the data packs in Data and their signed manifest (if present, or always when requirePak is true) using the embedded Ed25519
// public key. Returns true when no pak is present in loose mode (requirePak == false) or when pak verification
// succeeds. Returns false with a user-facing message (including "Repair files") if pak verification fails or
// required packaged files are missing/invalid.
class HnmoPak;
[[nodiscard]] std::string_view DefaultPublicKeyPem();
[[nodiscard]] bool InitializePak(
    std::string& errorOut,
    const std::filesystem::path& dataDir = L"Data",
    bool requirePak = false,
    std::string_view publicKeyPem = DefaultPublicKeyPem());
void SetPakForTests(HnmoPak pak);
void SetPakRootForTests(const std::filesystem::path& clientRoot);
void ResetPakForTests();
[[nodiscard]] bool IsPakActive();
[[nodiscard]] bool PakContains(std::wstring_view path);
[[nodiscard]] bool PakDirectoryExists(const std::filesystem::path& directory);
// True for a loose file below Data, Data_S9, shaders or fonts of the installed game which its verified pak does
// not hold: a leftover of an older installation, which had its data as loose files. The pak is the whole release,
// so such a file is not read, as if it were not there. False without a pak, for a file of the pak, for a path
// outside these folders, and for the files which stay loose beside the pak (LOOSE_FILES in
// web/tools/hnmo/pack-client-data.py says which and why): the player's macros and texture packs, the shop scripts
// and banners the game downloads, and a theme folder of the player's own.
[[nodiscard]] bool IsHiddenByPak(std::wstring_view path);
[[nodiscard]] bool ReadPakOrDiskBytes(
    std::wstring_view path,
    std::vector<uint8_t>& outBytes,
    std::string* errorOut = nullptr);
[[nodiscard]] FILE* OpenReadPakOrDisk(const wchar_t* path);
[[nodiscard]] std::vector<std::string> ListPakFiles(
    const std::filesystem::path& directory,
    std::string_view extension = {});
[[nodiscard]] std::vector<std::string> ListPakSubdirectories(const std::filesystem::path& directory);

// Checks every file of the signed list Data/hnmo.client.integrity.json. With `pak`, the list must also name the packs with
// the hashes of the pack manifest, so that a pack is hashed once and both signed files vouch for it.
[[nodiscard]] bool VerifyClientIntegrity(
    std::string& errorOut,
    const std::filesystem::path& rootDir = {},
    std::string_view publicKeyPem = DefaultPublicKeyPem(),
    const HnmoPak* pak = nullptr);
[[nodiscard]] bool VerifyPreConnectCreditState(
    std::string& errorOut,
    const std::filesystem::path& rootDir = {},
    std::string_view publicKeyPem = DefaultPublicKeyPem());

// Resolves the working directory from the executable's directory: moves up one level when running from
// a packaged `game/` subfolder beside the packs in `../Data` (or packaged parent root), keeping dev builds
// in place.
[[nodiscard]] std::filesystem::path ResolveWorkingDirectory(const std::filesystem::path& baseDir);

// True when `baseDir` (before or after ResolveWorkingDirectory) represents a packaged client installation
// that must verify its data packs and fail closed rather than falling back to loose files mode.
[[nodiscard]] bool DetectPackagedClientLayout(const std::filesystem::path& baseDir);
} // namespace Data::SeasonData
