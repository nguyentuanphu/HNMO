#include <chrono>
#include <cstdint>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <map>
#include <regex>
#include <set>
#include <string>
#include <string_view>
#include <vector>

#include <doctest.h>

#include "Data/SeasonData/HnmoPak.h"
#include "Data/SeasonData/SeasonDataRoot.h"
#include "Render/Terrain/ModulusTerrainFile.h"
#include "World/MapInfra/SeasonNineMaps.h"

namespace
{
namespace SeasonData = Data::SeasonData;
using SeasonData::Season;

// A fresh folder under the temp directory, removed when the test ends; one per process, so parallel cases
// cannot delete each other's files.
struct TempFolder
{
    std::filesystem::path path =
        std::filesystem::temp_directory_path() /
        ("mu_season_data_tests_" + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));

    TempFolder()
    {
        std::filesystem::remove_all(path);
        std::filesystem::create_directories(path);
    }
    ~TempFolder() { std::filesystem::remove_all(path); }
};

void WriteFile(const std::filesystem::path& path)
{
    std::filesystem::create_directories(path.parent_path());
    std::ofstream(path) << "season nine";
}

// A Data_S9 folder as the repository has it: a Season 9 only map, a changed map file and monster model,
// and files of folders the desktop never reads from it. The season is Season 6.3 again at the end.
struct SeasonFolder
{
    TempFolder folder;

    SeasonFolder()
    {
        WriteFile(folder.path / "World96" / "EncTerrain96.map");
        WriteFile(folder.path / "World96" / "TileGrass01.OZJ");
        WriteFile(folder.path / "Object96" / "Object01.bmd");
        WriteFile(folder.path / "World1" / "EncTerrain1.att");
        WriteFile(folder.path / "Monster" / "Monster01.bmd");
        WriteFile(folder.path / "NPC" / "smith.OZJ");
        WriteFile(folder.path / "Local" / "Item.bmd");
        WriteFile(folder.path / "Interface" / "newui_button.OZT");
        WriteFile(folder.path / "Player" / "Armor01.bmd");
        WriteFile(folder.path / "Item" / "Sword01.bmd");
        WriteFile(folder.path / "Sound" / "aRain.wav");
        WriteFile(folder.path / "Gate.bmd");
        SeasonData::SetSeasonRootFolder(folder.path);
    }
    ~SeasonFolder()
    {
        SeasonData::SetActiveSeason(Season::SeasonSix);
        SeasonData::SetSeasonRootFolder("Data_S9");
    }
};

std::vector<std::uint8_t> ReadAll(const std::filesystem::path& path)
{
    std::ifstream input(path, std::ios::binary);
    return {std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};
}
} // namespace

TEST_CASE("the season folders are the maps, the monster and NPC models and the shared folders [data][season_data]")
{
    CHECK(SeasonData::IsSeasonFolder(L"World96"));
    CHECK(SeasonData::IsSeasonFolder(L"world1"));
    CHECK(SeasonData::IsSeasonFolder(L"OBJECT92"));
    CHECK(SeasonData::IsSeasonFolder(L"Monster"));
    CHECK(SeasonData::IsSeasonFolder(L"npc"));
    CHECK_FALSE(SeasonData::IsSeasonFolder(L"World"));
    CHECK_FALSE(SeasonData::IsSeasonFolder(L"WorldMap"));
    CHECK_FALSE(SeasonData::IsSeasonFolder(L"Object1a"));
    CHECK_FALSE(SeasonData::IsSeasonFolder(L"Local"));
    CHECK_FALSE(SeasonData::IsSeasonFolder(L"Interface"));
    CHECK_FALSE(SeasonData::IsSeasonFolder(L"Logo"));
    for (const wchar_t* shared : {L"Item", L"player", L"SKILL", L"Effect", L"Sound", L"Music"})
    {
        CHECK(SeasonData::IsSeasonFolder(shared));
        CHECK(SeasonData::IsSharedFolder(shared));
    }
    CHECK_FALSE(SeasonData::IsSharedFolder(L"Monster"));
    CHECK_FALSE(SeasonData::IsSharedFolder(L"World96"));
}

TEST_CASE(
    "a shared file is one of Item, Player, Skill, Effect, Sound or Music below Data or Data_S9 [data][season_data]")
{
    CHECK(SeasonData::IsSharedPath(L"Data\\Item\\Sword01.bmd"));
    CHECK(SeasonData::IsSharedPath(L"data/player/player.bmd"));
    CHECK(SeasonData::IsSharedPath(L"Data_S9\\Sound\\aDungeon.wav"));
    CHECK_FALSE(SeasonData::IsSharedPath(L"Data\\Monster\\Monster01.bmd"));
    CHECK_FALSE(SeasonData::IsSharedPath(L"Data\\Item"));
    CHECK_FALSE(SeasonData::IsSharedPath(L"Data\\Local\\Item.bmd"));
    CHECK(SeasonData::ToDataPath(L"Data_S9\\Item\\x.jpg") == L"Data\\Item\\x.jpg");
    CHECK(SeasonData::ToDataPath(L"Data\\Item\\x.jpg") == L"Data\\Item\\x.jpg");
}

TEST_CASE("a Season 6.3 Realm reads Data only, also for files Data_S9 has [data][season_data]")
{
    SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonSix);

    CHECK(SeasonData::Resolve(L"Data\\World96\\EncTerrain96.map") == L"Data\\World96\\EncTerrain96.map");
    CHECK(SeasonData::Resolve(L"Data\\Monster\\Monster01.bmd") == L"Data\\Monster\\Monster01.bmd");
    CHECK(SeasonData::ResolveNamed(L"Data\\World96\\TileGrass01.jpg", L"Data\\World96\\TileGrass01.OZJ") ==
          L"Data\\World96\\TileGrass01.jpg");
}

TEST_CASE("a Season 9 Realm reads the files Data_S9 has from there [data][season_data]")
{
    SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonNine);

    CHECK(SeasonData::Resolve(L"Data\\World96\\EncTerrain96.map") == L"Data_S9\\World96\\EncTerrain96.map");
    CHECK(SeasonData::Resolve(L"Data\\Object96\\Object01.bmd") == L"Data_S9\\Object96\\Object01.bmd");
    CHECK(SeasonData::Resolve(L"Data\\World1\\EncTerrain1.att") == L"Data_S9\\World1\\EncTerrain1.att");
    CHECK(SeasonData::Resolve(L"Data\\Monster\\Monster01.bmd") == L"Data_S9\\Monster\\Monster01.bmd");
    CHECK(SeasonData::Resolve(L"Data\\NPC\\smith.OZJ") == L"Data_S9\\NPC\\smith.OZJ");
    CHECK(SeasonData::IsSeasonPath(SeasonData::Resolve(L"Data\\World96\\EncTerrain96.map")));
}

TEST_CASE("a Season 9 Realm matches Data_S9 files in any case and with either separator [data][season_data]")
{
    SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonNine);

    // The found path keeps the file's own spelling, as a case-sensitive file system needs.
    CHECK(SeasonData::Resolve(L"data/world96/encterrain96.MAP") == L"Data_S9\\World96\\EncTerrain96.map");
    CHECK(SeasonData::Resolve(L"DATA\\monster\\MONSTER01.bmd") == L"Data_S9\\Monster\\Monster01.bmd");
}

TEST_CASE("a Season 9 Realm reads Data for a file Data_S9 lacks [data][season_data]")
{
    SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonNine);

    CHECK(SeasonData::Resolve(L"Data\\World1\\EncTerrain1.map") == L"Data\\World1\\EncTerrain1.map");
    CHECK(SeasonData::Resolve(L"Data\\Monster\\Monster02.bmd") == L"Data\\Monster\\Monster02.bmd");
    CHECK_FALSE(SeasonData::IsSeasonPath(L"Data\\Monster\\Monster02.bmd"));
}

TEST_CASE("a Season 9 Realm never reads the tables, the interface or the files at the top of Data from Data_S9 "
          "[data][season_data]")
{
    SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonNine);

    // Local holds the texts and tables in Season 6.3's layout.
    CHECK(SeasonData::Resolve(L"Data\\Local\\Item.bmd") == L"Data\\Local\\Item.bmd");
    CHECK(SeasonData::Resolve(L"Data\\Interface\\newui_button.OZT") == L"Data\\Interface\\newui_button.OZT");
    CHECK(SeasonData::Resolve(L"Data\\Gate.bmd") == L"Data\\Gate.bmd");
    CHECK(SeasonData::Resolve(L"Data2\\World96\\EncTerrain96.map") == L"Data2\\World96\\EncTerrain96.map");
    CHECK(SeasonData::Resolve(L"Data\\World96") == L"Data\\World96");
}

TEST_CASE("a texture keeps the name the game asks for, moved to Data_S9 when the season has its file [data][season_data]")
{
    SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonNine);

    CHECK(SeasonData::ResolveNamed(L"Data\\World96\\TileGrass01.jpg", L"Data\\World96\\TileGrass01.OZJ") ==
          L"Data_S9\\World96\\TileGrass01.jpg");
    CHECK(SeasonData::ResolveNamed(L"Data\\World96\\TileGrass02.jpg", L"Data\\World96\\TileGrass02.OZJ") ==
          L"Data\\World96\\TileGrass02.jpg");
    // A name already moved is not moved again.
    CHECK(SeasonData::ResolveNamed(L"Data_S9\\World96\\TileGrass01.jpg", L"Data_S9\\World96\\TileGrass01.OZJ") ==
          L"Data_S9\\World96\\TileGrass01.jpg");
}

TEST_CASE("a Realm switch changes the folder of the next lookups both ways [data][season_data]")
{
    SeasonFolder season;
    const wchar_t* path = L"Data\\World1\\EncTerrain1.att";

    SeasonData::SetActiveSeason(Season::SeasonSix);
    CHECK(SeasonData::Resolve(path) == L"Data\\World1\\EncTerrain1.att");
    SeasonData::SetActiveSeason(Season::SeasonNine);
    CHECK(SeasonData::ActiveSeason() == Season::SeasonNine);
    CHECK(SeasonData::Resolve(path) == L"Data_S9\\World1\\EncTerrain1.att");
    SeasonData::SetActiveSeason(Season::SeasonSix);
    CHECK(SeasonData::Resolve(path) == L"Data\\World1\\EncTerrain1.att");
}

TEST_CASE("Data_S9 is listed once, so a lookup reads no file system [data][season_data]")
{
    SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonNine);

    // Season folders only: World96 (2), Object96, World1, Monster, NPC and the shared Player, Item and Sound;
    // not Local, Interface or Gate.bmd.
    CHECK(SeasonData::SeasonRootFileCount() == 9u);
    // A file added after the listing is not seen: lookups use the list, not the disk.
    WriteFile(season.folder.path / "World96" / "EncTerrain96.att");
    CHECK(SeasonData::Resolve(L"Data\\World96\\EncTerrain96.att") == L"Data\\World96\\EncTerrain96.att");
}

TEST_CASE("a missing Data_S9 folder leaves every path on Data [data][season_data]")
{
    TempFolder empty;
    SeasonData::SetSeasonRootFolder(empty.path / "no_such_folder");
    SeasonData::SetActiveSeason(Season::SeasonNine);

    CHECK(SeasonData::Resolve(L"Data\\World96\\EncTerrain96.map") == L"Data\\World96\\EncTerrain96.map");
    CHECK(SeasonData::SeasonRootFileCount() == 0u);

    SeasonData::SetActiveSeason(Season::SeasonSix);
    SeasonData::SetSeasonRootFolder("Data_S9");
}

TEST_CASE("a terrain file without the season magic is left to MapFileDecrypt [data][season_data]")
{
    namespace File = Render::Terrain::ModulusTerrainFile;
    const std::vector<std::uint8_t> seasonSix = {0x8f, 0xbe, 0x52, 0x62, 0x00, 0x01};
    CHECK_FALSE(File::Decode(seasonSix, File::MapMagic).has_value());
    const std::vector<std::uint8_t> attribute = {'A', 'T', 'T', 0x01, 0x00};
    CHECK_FALSE(File::Decode(attribute, File::MapMagic).has_value());
    const std::vector<std::uint8_t> tooShort = {'M', 'A', 'P', 0x01, 0x00, 0x01};
    const auto decoded = File::Decode(tooShort, File::MapMagic);
    REQUIRE(decoded.has_value());
    CHECK(decoded->empty());
}

TEST_CASE("the Season 9 terrain files decode to the layout of the Season 6.3 ones [data][season_data]")
{
    namespace File = Render::Terrain::ModulusTerrainFile;
    const std::filesystem::path world = std::filesystem::path(MU_TEST_S9_DATA_DIR) / "World96";
    if (!std::filesystem::exists(world / "EncTerrain96.map"))
    {
        MESSAGE("MU_TEST_SKIPPED: the repository's Data_S9 has no World96");
        return;
    }

    // EncTerrain96.map: version, map number, two texture layers and the alpha of 256 x 256 cells.
    const auto map = File::Decode(ReadAll(world / "EncTerrain96.map"), File::MapMagic);
    REQUIRE(map.has_value());
    CHECK(map->size() == 2u + 3u * 256u * 256u);
    CHECK((*map)[1] == 96u);

    // EncTerrain96.att: version, map number, 255 x 255, then a WORD a cell (BuxConvert is the reader's).
    const auto attribute = File::Decode(ReadAll(world / "EncTerrain96.att"), File::AttributeMagic);
    REQUIRE(attribute.has_value());
    CHECK(attribute->size() == 4u + 2u * 256u * 256u);
}

TEST_CASE("the Season 9 maps that share a data folder load it [data][season_data]")
{
    using World::SeasonNineMaps::SharedFilesFolder;
    CHECK(SharedFilesFolder(91) == 92);
    CHECK(SharedFilesFolder(92) == 92);
    CHECK(SharedFilesFolder(95) == 96);
    CHECK(SharedFilesFolder(96) == 96);
    CHECK(SharedFilesFolder(97) == 19);
    CHECK(SharedFilesFolder(98) == 99);
    CHECK(SharedFilesFolder(99) == 99);
    CHECK(SharedFilesFolder(100) == 101);
    CHECK(SharedFilesFolder(101) == 101);
    // Tormented Square and every Season 6.3 map keep the client's own rule.
    CHECK(SharedFilesFolder(102) == 0);
    for (int map = 0; map <= 90; ++map)
    {
        CHECK(SharedFilesFolder(map) == 0);
    }
}

TEST_CASE("the effect markers of the Season 9 maps are hidden there only [data][season_data]")
{
    using World::SeasonNineMaps::IsMarkerObject;
    CHECK(IsMarkerObject(95, 56));
    CHECK(IsMarkerObject(96, 67));
    CHECK_FALSE(IsMarkerObject(95, 55));
    CHECK(IsMarkerObject(91, 80));
    CHECK_FALSE(IsMarkerObject(91, 81));
    CHECK(IsMarkerObject(100, 27));
    CHECK(IsMarkerObject(101, 106));
    CHECK(IsMarkerObject(97, 6));
    CHECK(IsMarkerObject(98, 79));
    int seasonSixMarkers = 0;
    for (int map = 0; map <= 90; ++map)
    {
        for (int type = 0; type < 200; ++type)
        {
            seasonSixMarkers += IsMarkerObject(map, type) ? 1 : 0;
        }
    }
    CHECK(seasonSixMarkers == 0);
}

TEST_CASE("the maps only Season 9 has are 91, 92 and 95-102 [data][season_data]")
{
    using World::SeasonNineMaps::IsSeasonNineMap;
    for (const int map : {91, 92, 95, 96, 97, 98, 99, 100, 101, 102})
    {
        CHECK(IsSeasonNineMap(map));
    }
    for (int map = 0; map <= 90; ++map)
    {
        CHECK_FALSE(IsSeasonNineMap(map));
    }
    CHECK_FALSE(IsSeasonNineMap(93));
    CHECK_FALSE(IsSeasonNineMap(94));
    CHECK_FALSE(IsSeasonNineMap(103));
}

TEST_CASE("a file Data_S9 has is in the client whatever season plays [data][season_data]")
{
    const SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonSix);
    CHECK(SeasonData::HasSeasonCopy(L"Data/Monster/Monster01.bmd"));
    CHECK(SeasonData::HasSeasonCopy(L"Data\\NPC\\smith.OZJ"));
    CHECK_FALSE(SeasonData::HasSeasonCopy(L"Data/Monster/Monster02.bmd"));
    CHECK(SeasonData::HasSeasonCopy(L"Data/Item/Sword01.bmd"));
    // Outside the season folders Data_S9 is never read.
    CHECK_FALSE(SeasonData::HasSeasonCopy(L"Data/Local/Item.bmd"));
}

TEST_CASE("a Season 9 Realm reads the shared files Data_S9 has from there, Season 6.3 from Data [data][season_data]")
{
    SeasonFolder season;
    SeasonData::SetActiveSeason(Season::SeasonNine);
    CHECK(SeasonData::Resolve(L"Data\\Player\\Armor01.bmd") == L"Data_S9\\Player\\Armor01.bmd");
    CHECK(SeasonData::Resolve(L"Data\\Item\\Sword01.bmd") == L"Data_S9\\Item\\Sword01.bmd");
    CHECK(SeasonData::Resolve(L"Data\\Sound\\aRain.wav") == L"Data_S9\\Sound\\aRain.wav");
    CHECK(SeasonData::Resolve(L"Data\\Item\\Sword02.bmd") == L"Data\\Item\\Sword02.bmd");
    SeasonData::SetActiveSeason(Season::SeasonSix);
    CHECK(SeasonData::Resolve(L"Data\\Item\\Sword01.bmd") == L"Data\\Item\\Sword01.bmd");
}

TEST_CASE("packaged game/ subfolder resolves working directory to parent client/ beside the data packs [data][season_data]")
{
    const TempFolder root;
    const auto clientDir = root.path / "HNMO-client";
    const auto gameDir = clientDir / "game";
    std::filesystem::create_directories(gameDir);
    WriteFile(clientDir / "Data" / "hnmo.pak");

    // Packaged layout (with or without trailing slash, any case): resolves up to client/.
    CHECK(SeasonData::ResolveWorkingDirectory(gameDir) == clientDir);
    CHECK(SeasonData::ResolveWorkingDirectory(gameDir / "") == clientDir);

    const auto mixedCaseGame = root.path / "HNMO-client-upper" / "Game";
    std::filesystem::create_directories(mixedCaseGame);
    WriteFile((root.path / "HNMO-client-upper") / "Data" / "hnmo.pak");
    CHECK(SeasonData::ResolveWorkingDirectory(mixedCaseGame) == (root.path / "HNMO-client-upper"));

    // Any single pack marks the folder.
    const auto damaged = root.path / "HNMO-client-damaged";
    std::filesystem::create_directories(damaged / "game");
    WriteFile(damaged / "Data" / "hnmo-season9.pak");
    CHECK(SeasonData::ResolveWorkingDirectory(damaged / "game") == damaged);
    CHECK(SeasonData::DetectPackagedClientLayout(damaged / "game"));

    // Dev build folder (e.g. Release/) without packs in ../Data stays in the executable folder.
    const auto releaseDir = root.path / "out" / "Release";
    std::filesystem::create_directories(releaseDir);
    CHECK(SeasonData::ResolveWorkingDirectory(releaseDir) == releaseDir);

    // A game/ folder that already carries its own packs stays put.
    const auto selfContainedGame = root.path / "standalone" / "game";
    WriteFile(root.path / "standalone" / "Data" / "hnmo.pak");
    WriteFile(selfContainedGame / "Data" / "hnmo.pak");
    CHECK(SeasonData::ResolveWorkingDirectory(selfContainedGame) == selfContainedGame);
}

TEST_CASE("HnmoPak lists immediate files by extension and immediate subdirectories [data][season_data]")
{
    const auto pak = SeasonData::HnmoPak::CreateFromLayer0KeysForTests({
        "data/items/Group00_Sword.json",
        "data/items/Group01_Axe.json",
        "data/items/Models/Group00_Sword.json",
        "data/items/Models/SharedModels.json",
        "data/items/notes.txt",
        "data/interface/rmlui/themes/legacy/base.rcss",
        "data/interface/rmlui/themes/modern/base.rcss",
        "data/interface/rmlui/themes/readme.txt",
    });

    CHECK(pak.ListFilesInDirectory("Data\\Items", ".json") ==
          std::vector<std::string>{"group00_sword.json", "group01_axe.json"});
    CHECK(pak.ListFilesInDirectory("Data/Items/Models/", ".json") ==
          std::vector<std::string>{"group00_sword.json", "sharedmodels.json"});
    CHECK(pak.ListSubdirectories("Data/Interface/RmlUi/themes") ==
          std::vector<std::string>{"legacy", "modern"});
}

TEST_CASE("Data_S9 directory enumeration merges layer0 and layer1 and rejects missing paths [data][season_data]")
{
    struct ScopedPak
    {
        explicit ScopedPak(SeasonData::HnmoPak pak) { SeasonData::SetPakForTests(std::move(pak)); }
        ~ScopedPak() { SeasonData::ResetPakForTests(); }
    };

    auto pak = SeasonData::HnmoPak::CreateFromLayeredKeysForTests(
        {
            "data/world96/encterrain96.map",
            "data/world96/base_only.bmd",
            "data/effect/base/flare.bmd",
        },
        {
            "data/world96/s9_overlay.bmd",
            "data/world96/base_only.bmd",
            "data/effect/custom/s9_fx.bmd",
            "data/s9only/exclusive.ozj",
        });

    const ScopedPak scopedPak(std::move(pak));

    CHECK(SeasonData::PakDirectoryExists(L"Data_S9/World96"));
    CHECK(SeasonData::PakDirectoryExists(L"Data_S9/Effect/Custom"));
    CHECK(SeasonData::PakDirectoryExists(L"Data_S9/S9Only"));
    CHECK_FALSE(SeasonData::PakDirectoryExists(L"Data/S9Only"));
    CHECK_FALSE(SeasonData::PakDirectoryExists(L"Data_S9/MissingDir"));
    CHECK_FALSE(SeasonData::PakDirectoryExists(L"Data_S9/../Effect/Base"));

    CHECK(SeasonData::ListPakFiles(L"Data_S9\\World96", ".bmd") ==
          std::vector<std::string>{"base_only.bmd", "s9_overlay.bmd"});
    CHECK(SeasonData::ListPakFiles(L"Data/World96", ".bmd") ==
          std::vector<std::string>{"base_only.bmd"});
    CHECK(SeasonData::ListPakFiles(L"Data_S9/MissingDir", ".bmd").empty());

    CHECK(SeasonData::ListPakSubdirectories(L"Data_S9/Effect") ==
          std::vector<std::string>{"base", "custom"});
    CHECK(SeasonData::ListPakSubdirectories(L"Data/Effect") ==
          std::vector<std::string>{"base"});
    CHECK(SeasonData::ListPakSubdirectories(L"Data_S9/MissingDir").empty());
}

TEST_CASE("packaged layout rejects directory masks, deleted parent pak, and detects dev vs shipped deterministically [data][season_data]")
{
    const TempFolder root;

    // NC-2: fake directory at game/Data/hnmo.pak must NOT shadow parent packaged root.
    {
        const auto clientDir = root.path / "dir_mask_client";
        const auto gameDir = clientDir / "game";
        std::filesystem::create_directories(gameDir / "Data" / "hnmo.pak");
        WriteFile(clientDir / "Data" / "hnmo.pak");
        CHECK(SeasonData::ResolveWorkingDirectory(gameDir) == clientDir);
        CHECK(SeasonData::DetectPackagedClientLayout(gameDir));
    }

    // NC-10: the packs in parent/Data deleted while manifest + HNMO.exe remain resolves up to clientDir and fails closed.
    {
        const auto clientDir = root.path / "damaged_packaged_client";
        const auto gameDir = clientDir / "game";
        std::filesystem::create_directories(gameDir);
        WriteFile(clientDir / "HNMO.exe");
        WriteFile(clientDir / "Data" / "hnmo.pak.manifest.json");

        for (int iteration = 0; iteration < 32; ++iteration)
        {
            CHECK(SeasonData::ResolveWorkingDirectory(gameDir) == clientDir);
            CHECK(SeasonData::DetectPackagedClientLayout(gameDir));
        }

        std::string err;
        CHECK_FALSE(SeasonData::InitializePak(err, clientDir / "Data", true));
        CHECK(err.find("Repair files") != std::string::npos);

        // Even deleting everything in Data still resolves up beside HNMO.exe and requires PAK.
        std::filesystem::remove_all(clientDir / "Data");
        std::filesystem::create_directories(clientDir / "Data");
        CHECK(SeasonData::ResolveWorkingDirectory(gameDir) == clientDir);
        CHECK(SeasonData::DetectPackagedClientLayout(gameDir));
        err.clear();
        CHECK_FALSE(SeasonData::InitializePak(err, clientDir / "Data", true));
        CHECK(err.find("Repair files") != std::string::npos);
    }

    // Dev build layouts stay in place and remain in loose mode.
    {
        const auto releaseDir = root.path / "dev_out" / "Release";
        std::filesystem::create_directories(releaseDir / "Data" / "Local");
        CHECK(SeasonData::ResolveWorkingDirectory(releaseDir) == releaseDir);
        CHECK_FALSE(SeasonData::DetectPackagedClientLayout(releaseDir));

        const auto devGameDir = root.path / "dev_parent" / "game";
        std::filesystem::create_directories(devGameDir / "Data" / "Local");
        WriteFile(root.path / "dev_parent" / "HNMO.exe");
        CHECK(SeasonData::ResolveWorkingDirectory(devGameDir) == devGameDir);
        CHECK_FALSE(SeasonData::DetectPackagedClientLayout(devGameDir));
    }
}

TEST_CASE("old loose-file player install with HNMO.exe or version stamp and stale Data requires pak instead of booting loose assets [data][season_data]")
{
    const TempFolder root;

    // Case 1: Single-folder old loose install (HNMO.exe next to stale Data/Local, without packs).
    {
        const auto staleRoot = root.path / "stale_single_root";
        WriteFile(staleRoot / "HNMO.exe");
        WriteFile(staleRoot / "Data" / "Local" / "Item.bmd");

        CHECK(SeasonData::DetectPackagedClientLayout(staleRoot));
        std::string err;
        CHECK_FALSE(SeasonData::InitializePak(err, staleRoot / "Data", true));
        CHECK(err.find("Repair files") != std::string::npos);
    }

    // Case 2: Shipped client/game layout with parent version stamp + stale game/Data/Local (without packs).
    {
        const auto clientRoot = root.path / "stale_shipped_root";
        const auto gameDir = clientRoot / "game";
        std::filesystem::create_directories(gameDir);
        WriteFile(clientRoot / "HNMO.exe");
        WriteFile(clientRoot / "client-version.txt");
        WriteFile(gameDir / "Data" / "Local" / "Item.bmd");

        CHECK(SeasonData::DetectPackagedClientLayout(gameDir));
        std::string err;
        CHECK_FALSE(SeasonData::InitializePak(err, gameDir / "Data", true));
        CHECK(err.find("Repair files") != std::string::npos);
    }
}

namespace
{
std::string StripCmakeComments(std::string_view text)
{
    std::string out;
    out.reserve(text.size());
    bool inComment = false;
    for (std::size_t i = 0; i < text.size(); ++i)
    {
        if (text[i] == '#')
            inComment = true;
        if (text[i] == '\n')
        {
            inComment = false;
            out.push_back('\n');
            continue;
        }
        if (!inComment)
            out.push_back(text[i]);
    }
    return out;
}

std::vector<std::string> SplitWhitespaceTokens(std::string_view block)
{
    std::vector<std::string> tokens;
    std::string cur;
    bool inQuote = false;
    for (std::size_t i = 0; i < block.size(); ++i)
    {
        const char ch = block[i];
        if (ch == '"')
        {
            inQuote = !inQuote;
            continue;
        }
        if (!inQuote && (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n'))
        {
            if (!cur.empty())
            {
                tokens.push_back(std::move(cur));
                cur.clear();
            }
            continue;
        }
        cur.push_back(ch);
    }
    if (!cur.empty())
        tokens.push_back(std::move(cur));
    return tokens;
}

std::string NormalizeCmakeSourceToken(std::string token, const std::filesystem::path& cmakeDir,
                                      const std::filesystem::path& clientRoot)
{
    auto replaceAll = [](std::string& s, std::string_view from, std::string_view to) {
        std::size_t pos = 0;
        while ((pos = s.find(from, pos)) != std::string::npos)
        {
            s.replace(pos, from.size(), to);
            pos += to.size();
        }
    };
    replaceAll(token, "${CMAKE_SOURCE_DIR}/", "");
    replaceAll(token, "${MU_GAME_SOURCE}/", "src/source/");
    replaceAll(token, "${MU_SOURCE}/", "src/source/");
    replaceAll(token, "\\", "/");
    if (token.rfind("src/", 0) == 0)
        return (clientRoot / token).lexically_normal().generic_string();
    return (cmakeDir / token).lexically_normal().generic_string();
}

std::vector<std::string> CollectBalancedCalls(const std::string& text, const std::string& fnName)
{
    std::vector<std::string> bodies;
    std::size_t pos = 0;
    while ((pos = text.find(fnName, pos)) != std::string::npos)
    {
        const bool wordBefore =
            pos == 0 || (!std::isalnum(static_cast<unsigned char>(text[pos - 1])) && text[pos - 1] != '_');
        std::size_t open = pos + fnName.size();
        while (open < text.size() &&
               (text[open] == ' ' || text[open] == '\t' || text[open] == '\r' || text[open] == '\n'))
            ++open;
        if (!wordBefore || open >= text.size() || text[open] != '(')
        {
            pos += fnName.size();
            continue;
        }
        int depth = 0;
        std::size_t i = open;
        for (; i < text.size(); ++i)
        {
            if (text[i] == '(')
                ++depth;
            else if (text[i] == ')')
            {
                if (--depth == 0)
                {
                    bodies.push_back(text.substr(open + 1, i - open - 1));
                    break;
                }
            }
        }
        pos = i + 1;
    }
    return bodies;
}

std::set<std::string> CollectObjectLibraryNames(const std::string& rawCmakeText)
{
    const std::string text = StripCmakeComments(rawCmakeText);
    std::set<std::string> names;
    for (const std::string& body : CollectBalancedCalls(text, "mu_add_test_objects"))
    {
        const auto tokens = SplitWhitespaceTokens(body);
        for (std::size_t i = 0; i + 1 < tokens.size(); ++i)
        {
            if (tokens[i] == "NAME")
            {
                names.insert(tokens[i + 1]);
                break;
            }
        }
    }
    for (const std::string& body : CollectBalancedCalls(text, "add_library"))
    {
        const auto tokens = SplitWhitespaceTokens(body);
        if (tokens.size() >= 2 && tokens[1] == "OBJECT")
            names.insert(tokens[0]);
    }
    return names;
}

std::vector<std::string> CheckCmakePakTestLinkage(const std::string& rawCmakeText,
                                                  const std::filesystem::path& cmakeDir,
                                                  const std::filesystem::path& clientRoot,
                                                  const std::string& label,
                                                  const std::set<std::string>& knownObjectLibs)
{
    const std::string text = StripCmakeComments(rawCmakeText);
    const std::regex pakSymbolRegex(
        R"(\b(?:Data::)?(?:SeasonData::)?(ReadPakOrDiskBytes|OpenReadPakOrDisk|PakContains|PakDirectoryExists|ListPakFiles|ListPakSubdirectories|InitializePak|IsPakActive)\b)");

    std::vector<std::string> failures;

    for (const std::string& body : CollectBalancedCalls(text, "mu_add_test_objects"))
    {
        const auto tokens = SplitWhitespaceTokens(body);
        std::string objName;
        std::set<std::string> objLibs;
        enum class Section { None, Name, Sources, LinkLibs } section = Section::None;
        for (const std::string& tok : tokens)
        {
            if (tok == "NAME") { section = Section::Name; continue; }
            if (tok == "SOURCES") { section = Section::Sources; continue; }
            if (tok == "LINK_LIBS") { section = Section::LinkLibs; continue; }
            if (section == Section::Name && objName.empty()) objName = tok;
            else if (section == Section::LinkLibs) objLibs.insert(tok);
        }
        for (const std::string& lib : objLibs)
        {
            if (knownObjectLibs.count(lib) > 0)
            {
                failures.push_back(label + " OBJECT library '" + objName + "' must not list OBJECT library '" + lib +
                                   "' in LINK_LIBS (CMake does not propagate OBJECT files across OBJECT libraries).");
            }
        }
    }

    std::map<std::string, std::set<std::string>> extraLibs;
    for (const std::string& body : CollectBalancedCalls(text, "target_link_libraries"))
    {
        const auto tokens = SplitWhitespaceTokens(body);
        if (tokens.empty())
            continue;
        const std::string& target = tokens[0];
        for (std::size_t i = 1; i < tokens.size(); ++i)
        {
            if (tokens[i] != "PRIVATE" && tokens[i] != "PUBLIC" && tokens[i] != "INTERFACE")
                extraLibs[target].insert(tokens[i]);
        }
    }

    struct TargetDecl
    {
        std::string name;
        std::vector<std::string> sources;
        std::set<std::string> libs;
    };
    std::vector<TargetDecl> targets;

    for (const std::string& body : CollectBalancedCalls(text, "mu_add_test"))
    {
        const auto tokens = SplitWhitespaceTokens(body);
        TargetDecl decl;
        enum class Section { None, Name, Sources, LinkLibs, Other } section = Section::None;
        for (const std::string& tok : tokens)
        {
            if (tok == "NAME") { section = Section::Name; continue; }
            if (tok == "SOURCES") { section = Section::Sources; continue; }
            if (tok == "LINK_LIBS") { section = Section::LinkLibs; continue; }
            if (tok == "RESOURCE_LOCK" || tok == "WILL_FAIL") { section = Section::Other; continue; }
            if (section == Section::Name && decl.name.empty()) decl.name = tok;
            else if (section == Section::Sources) decl.sources.push_back(tok);
            else if (section == Section::LinkLibs) decl.libs.insert(tok);
        }
        if (!decl.name.empty())
        {
            if (auto it = extraLibs.find(decl.name); it != extraLibs.end())
                decl.libs.insert(it->second.begin(), it->second.end());
            targets.push_back(std::move(decl));
        }
    }

    for (const std::string& body : CollectBalancedCalls(text, "add_executable"))
    {
        const auto tokens = SplitWhitespaceTokens(body);
        if (tokens.empty())
            continue;
        TargetDecl decl;
        decl.name = tokens[0];
        for (std::size_t i = 1; i < tokens.size(); ++i)
        {
            if (tokens[i] != "WIN32" && tokens[i] != "MACOSX_BUNDLE" && tokens[i] != "EXCLUDE_FROM_ALL")
                decl.sources.push_back(tokens[i]);
        }
        if (auto it = extraLibs.find(decl.name); it != extraLibs.end())
            decl.libs.insert(it->second.begin(), it->second.end());
        targets.push_back(std::move(decl));
    }

    const std::string gameSrcPrefix = (clientRoot / "src" / "source").lexically_normal().generic_string();
    for (const TargetDecl& target : targets)
    {
        if (target.libs.count("MuClient") || target.libs.count("mu_test_winmain"))
            continue;

        const bool hasSeasonDataObj = target.libs.count("mu_test_season_data") > 0;
        const bool hasPathResolve = target.libs.count("mu_test_path_resolve") > 0;
        if (hasSeasonDataObj && !hasPathResolve)
        {
            failures.push_back(label + " target '" + target.name +
                               "' links 'mu_test_season_data' without 'mu_test_path_resolve' (needed on macOS/Linux).");
            continue;
        }

        bool hasDirectSeasonData = false;
        bool hasDirectPak = false;
        std::vector<std::string> pakUsers;

        for (const std::string& rawSrc : target.sources)
        {
            const std::string norm = NormalizeCmakeSourceToken(rawSrc, cmakeDir, clientRoot);
            if (norm.find("Data/SeasonData/SeasonDataRoot.cpp") != std::string::npos)
                hasDirectSeasonData = true;
            if (norm.find("Data/SeasonData/HnmoPak.cpp") != std::string::npos)
                hasDirectPak = true;
            if (norm.rfind(gameSrcPrefix, 0) != 0)
                continue;
            if (norm.find("Data/SeasonData/") != std::string::npos)
                continue;

            std::ifstream srcIn(norm);
            if (!srcIn.good())
                continue;
            const std::string srcContent((std::istreambuf_iterator<char>(srcIn)), std::istreambuf_iterator<char>());
            if (std::regex_search(srcContent, pakSymbolRegex))
                pakUsers.push_back(rawSrc);
        }

        if (pakUsers.empty())
            continue;

        const bool hasDirectLinks = hasDirectSeasonData && hasDirectPak &&
            target.libs.count("OpenSSL::Crypto") && target.libs.count("ZLIB::ZLIB") && hasPathResolve;
        if (!(hasSeasonDataObj && hasPathResolve) && !hasDirectLinks)
        {
            failures.push_back(label + " target '" + target.name + "' compiles '" + pakUsers.front() +
                               "' which uses SeasonData pak APIs, but does not link MuClient or "
                               "(mu_test_season_data + mu_test_path_resolve).");
        }
    }
    return failures;
}
} // namespace

TEST_CASE("standalone test targets compiling SeasonData callers link pak dependencies [data][season_data]")
{
    const std::filesystem::path clientRoot(MU_CLIENT_ROOT);
    const std::filesystem::path testsRoot = clientRoot / "tests";
    REQUIRE(std::filesystem::is_directory(testsRoot));

    std::vector<std::pair<std::string, std::pair<std::filesystem::path, std::string>>> cmakeFiles;
    std::set<std::string> knownObjectLibs;
    for (const auto& entry : std::filesystem::recursive_directory_iterator(testsRoot))
    {
        if (!entry.is_regular_file() || entry.path().filename() != "CMakeLists.txt")
            continue;
        std::ifstream in(entry.path());
        REQUIRE(in.good());
        const std::string text((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());
        const std::string rel = std::filesystem::relative(entry.path(), clientRoot).generic_string();
        for (const std::string& objName : CollectObjectLibraryNames(text))
            knownObjectLibs.insert(objName);
        cmakeFiles.push_back({rel, {entry.path().parent_path(), text}});
    }

    std::vector<std::string> allFailures;
    for (const auto& [rel, dirAndText] : cmakeFiles)
    {
        for (std::string& failure :
             CheckCmakePakTestLinkage(dirAndText.second, dirAndText.first, clientRoot, rel, knownObjectLibs))
        {
            allFailures.push_back(std::move(failure));
        }
    }

    for (const std::string& failure : allFailures)
    {
        FAIL_CHECK(failure);
    }
    CHECK(allFailures.empty());

    // Negative controls: reject missing pak libs, incomplete direct deps, missing mu_test_path_resolve, and nested OBJECT libs.
    const std::string missingSeasonDataCmake =
        "mu_add_test(\n"
        "    NAME broken_render_test\n"
        "    SOURCES ${CMAKE_SOURCE_DIR}/src/source/Render/PostProcessing/ColorGradingTable.cpp\n"
        "    LINK_LIBS SDL3::SDL3\n"
        ")\n";
    const auto missingResult = CheckCmakePakTestLinkage(
        missingSeasonDataCmake, testsRoot / "render", clientRoot, "negative_missing", knownObjectLibs);
    REQUIRE(missingResult.size() == 1);
    CHECK(missingResult[0].find("broken_render_test") != std::string::npos);

    const std::string missingPathResolveCmake =
        "mu_add_test(\n"
        "    NAME broken_missing_path_resolve\n"
        "    SOURCES ${CMAKE_SOURCE_DIR}/src/source/Render/PostProcessing/ColorGradingTable.cpp\n"
        "    LINK_LIBS SDL3::SDL3 mu_test_season_data\n"
        ")\n";
    const auto missingPathResolveResult = CheckCmakePakTestLinkage(
        missingPathResolveCmake, testsRoot / "render", clientRoot, "negative_path_resolve", knownObjectLibs);
    REQUIRE(missingPathResolveResult.size() == 1);
    CHECK(missingPathResolveResult[0].find("broken_missing_path_resolve") != std::string::npos);

    const std::string nestedObjectLibCmake =
        "mu_add_test_objects(NAME broken_nested_object_lib\n"
        "    SOURCES ${MU_GAME_SOURCE}/Data/SeasonData/SeasonDataRoot.cpp\n"
        "    LINK_LIBS OpenSSL::Crypto mu_test_path_resolve)\n";
    const auto nestedObjectResult = CheckCmakePakTestLinkage(
        nestedObjectLibCmake, testsRoot, clientRoot, "negative_nested_object", knownObjectLibs);
    REQUIRE(nestedObjectResult.size() == 1);
    CHECK(nestedObjectResult[0].find("broken_nested_object_lib") != std::string::npos);

    const std::string partialDirectDepsCmake =
        "mu_add_test(\n"
        "    NAME broken_direct_pak_deps\n"
        "    SOURCES\n"
        "        ${CMAKE_SOURCE_DIR}/src/source/Render/PostProcessing/ColorGradingTable.cpp\n"
        "        ${CMAKE_SOURCE_DIR}/src/source/Data/SeasonData/SeasonDataRoot.cpp\n"
        "        ${CMAKE_SOURCE_DIR}/src/source/Data/SeasonData/HnmoPak.cpp\n"
        "    LINK_LIBS OpenSSL::Crypto\n"
        ")\n";
    const auto partialResult = CheckCmakePakTestLinkage(
        partialDirectDepsCmake, testsRoot / "render", clientRoot, "negative_partial", knownObjectLibs);
    REQUIRE(partialResult.size() == 1);
    CHECK(partialResult[0].find("broken_direct_pak_deps") != std::string::npos);
}

TEST_CASE("ResolveWorkingDirectory walks out of a macOS .app bundle to the sibling data packs [data][season_data]")
{
    TempFolder root;
    const std::filesystem::path appResources = root.path / "HNMO.app" / "Contents" / "Resources";
    const std::filesystem::path gameMacOs = appResources / "HNMO-game.app" / "Contents" / "MacOS";
    const std::filesystem::path gameResources = appResources / "HNMO-game.app" / "Contents" / "Resources";
    std::filesystem::create_directories(gameMacOs);
    std::filesystem::create_directories(gameResources);
    WriteFile(appResources / "Data" / "hnmo.pak");

    CHECK(SeasonData::ResolveWorkingDirectory(gameMacOs) == appResources);
    CHECK(SeasonData::ResolveWorkingDirectory(gameResources) == appResources);

    TempFolder standalone;
    const std::filesystem::path standaloneResources = standalone.path / "Main.app" / "Contents" / "Resources";
    const std::filesystem::path standaloneMacOs = standalone.path / "Main.app" / "Contents" / "MacOS";
    std::filesystem::create_directories(standaloneMacOs);
    WriteFile(standaloneResources / "Data" / "hnmo.pak");
    CHECK(SeasonData::ResolveWorkingDirectory(standaloneMacOs) == standaloneResources);

    TempFolder devBuild;
    const std::filesystem::path devMacOs = devBuild.path / "Main.app" / "Contents" / "MacOS";
    std::filesystem::create_directories(devMacOs);
    CHECK(SeasonData::ResolveWorkingDirectory(devMacOs) == devMacOs);
}

TEST_CASE("pak key resolution handles ancestor data/data_s9/shaders folders, nested paths, and rejects traversal [data][season_data]")
{
    struct ScopedPak
    {
        explicit ScopedPak(SeasonData::HnmoPak pak) { SeasonData::SetPakForTests(std::move(pak)); }
        ~ScopedPak() { SeasonData::ResetPakForTests(); }
    };

    const ScopedPak scopedPak(SeasonData::HnmoPak::CreateFromEntriesForTests({
        {"fonts/dejavusans.ttf", "top-level-font"},
        {"fonts/sub/foo..bar.ttf", "double-dot-filename"},
        {"data/fonts/nested.ttf", "nested-data-font"},
        {"data/fonts/dejavusans.ttf", "nested-data-dejavu"},
        {"data/interface/rmlui/themes/parent/fonts/body.ttf", "theme-font"},
        {"data/item/sword.bmd", "s6-sword"},
        {"shaders/basic.vert", "top-level-shader"},
        {"data/shaders/inner.vert", "nested-data-shader"},
    }));

    const std::wstring winDrive = std::wstring(1, L'X') + L":\\";
    const auto winPath = [&winDrive](std::wstring_view rel) { return winDrive + std::wstring(rel); };

    // With known client roots whose ancestors contain data, data_s9, or shaders:
    const std::vector<std::wstring> clientRoots = {
        winPath(L"data\\HNMO-client"),
        winPath(L"data_s9\\HNMO-client"),
        winPath(L"shaders\\HNMO-client"),
        winPath(L"data"),
        L"/data/hnmo-client",
        L"/data_s9/hnmo-client",
        L"/shaders/hnmo-client",
    };
    for (const std::wstring& clientRoot : clientRoots)
    {
        CAPTURE(std::filesystem::path(clientRoot).generic_string());
        SeasonData::SetPakRootForTests(clientRoot);

        const std::filesystem::path root(clientRoot);
        const std::filesystem::path fontPath = root / L"fonts" / L"DejaVuSans.ttf";
        CHECK(SeasonData::PakContains(fontPath.wstring()));
        std::vector<std::uint8_t> bytes;
        REQUIRE(SeasonData::ReadPakOrDiskBytes(fontPath.wstring(), bytes));
        CHECK(std::string(bytes.begin(), bytes.end()) == "top-level-font");

        // Filenames containing ".." (not a traversal segment) stay valid.
        CHECK(SeasonData::PakContains((root / L"fonts" / L"sub" / L"foo..bar.ttf").wstring()));

        // Nested Data/fonts/... must resolve to data/fonts/..., NOT top-level fonts/...
        const std::filesystem::path nestedFont = root / L"Data" / L"fonts" / L"DejaVuSans.ttf";
        bytes.clear();
        REQUIRE(SeasonData::ReadPakOrDiskBytes(nestedFont.wstring(), bytes));
        CHECK(std::string(bytes.begin(), bytes.end()) == "nested-data-dejavu");
        CHECK(SeasonData::PakContains((root / L"Data" / L"fonts" / L"nested.ttf").wstring()));

        // Nested Data/Interface/RmlUi/themes/parent/fonts/body.ttf stays under data/...
        const std::filesystem::path themeFont =
            root / L"Data" / L"Interface" / L"RmlUi" / L"themes" / L"parent" / L"fonts" / L"body.ttf";
        bytes.clear();
        REQUIRE(SeasonData::ReadPakOrDiskBytes(themeFont.wstring(), bytes));
        CHECK(std::string(bytes.begin(), bytes.end()) == "theme-font");

        // Top-level shaders/... and nested Data/shaders/... stay distinct.
        bytes.clear();
        REQUIRE(SeasonData::ReadPakOrDiskBytes((root / L"shaders" / L"basic.vert").wstring(), bytes));
        CHECK(std::string(bytes.begin(), bytes.end()) == "top-level-shader");
        bytes.clear();
        REQUIRE(SeasonData::ReadPakOrDiskBytes((root / L"Data" / L"shaders" / L"inner.vert").wstring(), bytes));
        CHECK(std::string(bytes.begin(), bytes.end()) == "nested-data-shader");

        // Strict ".." traversal rejection anywhere in the path.
        CHECK_FALSE(SeasonData::PakContains((root / L"Data" / L".." / L"fonts" / L"DejaVuSans.ttf").wstring()));
        CHECK_FALSE(SeasonData::PakContains((root / L"fonts" / L".." / L"Data" / L"Item" / L"sword.bmd").wstring()));
        CHECK_FALSE(SeasonData::PakContains((root / L".." / L"HNMO-client" / L"fonts" / L"DejaVuSans.ttf").wstring()));
        CHECK_FALSE(SeasonData::PakContains(L"Data_S9/../fonts/DejaVuSans.ttf"));
        CHECK_FALSE(SeasonData::PakContains(L"fonts/../Data/Item/sword.bmd"));

        // Unrelated absolute paths outside the active client root must not map into the pak.
        CHECK_FALSE(SeasonData::PakContains(winPath(L"unrelated\\fonts\\DejaVuSans.ttf")));
        CHECK_FALSE(SeasonData::PakContains(L"/unrelated/fonts/DejaVuSans.ttf"));
    }

    // Relative Data_S9 layer 1 vs layer 0 disambiguation with known client root:
    {
        auto layered = SeasonData::HnmoPak::CreateFromLayeredKeysForTests(
            {"data/item/sword.bmd", "fonts/dejavusans.ttf", "shaders/basic.vert"},
            {"data/item/sword.bmd", "data/world96/s9_only.bmd"});
        SeasonData::SetPakForTests(std::move(layered));
        SeasonData::SetPakRootForTests(winPath(L"data\\HNMO-client"));
        CHECK(SeasonData::PakContains(winPath(L"data\\HNMO-client\\Data_S9\\World96\\s9_only.bmd")));
        CHECK_FALSE(SeasonData::PakContains(winPath(L"data\\HNMO-client\\Data\\World96\\s9_only.bmd")));
        CHECK(SeasonData::PakContains(winPath(L"data\\HNMO-client\\fonts\\DejaVuSans.ttf")));
        CHECK(SeasonData::PakContains(winPath(L"data\\HNMO-client\\shaders\\basic.vert")));
        CHECK_FALSE(SeasonData::PakContains(winPath(L"data\\HNMO-client\\Data_S9\\..\\fonts\\DejaVuSans.ttf")));
        CHECK_FALSE(SeasonData::PakContains(winPath(L"data\\HNMO-client\\Data\\fonts\\DejaVuSans.ttf")));
    }

    // Fallback mode (no registered client root, e.g. SetPakForTests only):
    {
        SeasonData::SetPakForTests(SeasonData::HnmoPak::CreateFromEntriesForTests({
            {"fonts/dejavusans.ttf", "top-level-font"},
            {"data/fonts/dejavusans.ttf", "nested-data-dejavu"},
            {"data/interface/rmlui/themes/parent/fonts/body.ttf", "theme-font"},
            {"shaders/basic.vert", "top-level-shader"},
        }));

        const std::vector<std::wstring> fallbackFonts = {
            winPath(L"data\\HNMO-client\\fonts\\DejaVuSans.ttf"),
            winPath(L"data_s9\\HNMO-client\\fonts\\DejaVuSans.ttf"),
            winPath(L"shaders\\HNMO-client\\fonts\\DejaVuSans.ttf"),
            L"/data/hnmo-client/fonts/DejaVuSans.ttf",
            L"/data_s9/hnmo-client/fonts/DejaVuSans.ttf",
            L"/shaders/hnmo-client/fonts/DejaVuSans.ttf",
        };
        for (const std::wstring& fontPath : fallbackFonts)
        {
            CAPTURE(std::filesystem::path(fontPath).generic_string());
            std::vector<std::uint8_t> bytes;
            REQUIRE(SeasonData::ReadPakOrDiskBytes(fontPath, bytes));
            CHECK(std::string(bytes.begin(), bytes.end()) == "top-level-font");
        }

        std::vector<std::uint8_t> bytes;
        REQUIRE(SeasonData::ReadPakOrDiskBytes(winPath(L"data\\HNMO-client\\Data\\fonts\\DejaVuSans.ttf"), bytes));
        CHECK(std::string(bytes.begin(), bytes.end()) == "nested-data-dejavu");
        bytes.clear();
        REQUIRE(SeasonData::ReadPakOrDiskBytes(
            winPath(L"data\\HNMO-client\\Data\\Interface\\RmlUi\\themes\\parent\\fonts\\body.ttf"), bytes));
        CHECK(std::string(bytes.begin(), bytes.end()) == "theme-font");
        CHECK(SeasonData::PakContains(winPath(L"data\\HNMO-client\\shaders\\basic.vert")));
        CHECK_FALSE(SeasonData::PakContains(winPath(L"data\\HNMO-client\\Data\\..\\fonts\\DejaVuSans.ttf")));
        CHECK_FALSE(SeasonData::PakContains(L"Data_S9/../fonts/DejaVuSans.ttf"));
    }
}

TEST_CASE("the installed game reads no loose file an older installation left behind [data][season_data]")
{
    struct ResetPak
    {
        ~ResetPak() { SeasonData::ResetPakForTests(); }
    } resetPak;
    const TempFolder client;
    const auto root = client.path;
    const std::vector<std::filesystem::path> leftovers = {
        root / "Data" / "Item" / "removed.bmd",
        root / "Data_S9" / "World96" / "removed.map",
        root / "shaders" / "removed.vert",
        root / "fonts" / "removed.ttf",
        // Files put into a theme of the release.
        root / "Data" / "Interface" / "RmlUi" / "themes" / "legacy" / "extra.rcss",
        root / "Data_S9" / "Macro.txt",
    };
    const std::vector<std::filesystem::path> staysLoose = {
        root / "Data" / "Macro.txt",
        root / "Data" / "TexturePacks" / "upscaled" / "Item" / "sword.OZJ",
        root / "Data" / "InGameShopScript" / "512.2030.001" / "IBSProduct.txt",
        root / "Data" / "InGameShopBanner" / "512.2030.001" / "IBSBanner.txt",
        root / "Data" / "hnmo.client.integrity.json",
        root / "Data" / "Interface" / "RmlUi" / "themes" / "my-own" / "base.rcss",
        root / "client.ini",
    };
    for (const auto* files : {&leftovers, &staysLoose})
    {
        for (const auto& file : *files)
        {
            WriteFile(file);
        }
    }
    WriteFile(root / "Data" / "Item" / "sword.bmd");

    std::vector<std::uint8_t> bytes;
    // A developer's folder has no pak: every loose file is read.
    for (const auto& file : leftovers)
    {
        CAPTURE(file.generic_string());
        CHECK_FALSE(SeasonData::IsHiddenByPak(file.wstring()));
        CHECK(SeasonData::ReadPakOrDiskBytes(file.wstring(), bytes));
    }

    SeasonData::SetPakForTests(SeasonData::HnmoPak::CreateFromEntriesForTests({
        {"data/item/sword.bmd", "release"},
        {"data/interface/rmlui/themes/legacy/base.rcss", "body {}"},
    }));
    SeasonData::SetPakRootForTests(root);

    REQUIRE(SeasonData::ReadPakOrDiskBytes((root / "Data" / "Item" / "sword.bmd").wstring(), bytes));
    CHECK(std::string(bytes.begin(), bytes.end()) == "release");
    CHECK_FALSE(SeasonData::IsHiddenByPak((root / "Data" / "Item" / "sword.bmd").wstring()));
    for (const auto& file : leftovers)
    {
        CAPTURE(file.generic_string());
        CHECK(SeasonData::IsHiddenByPak(file.wstring()));
        CHECK_FALSE(SeasonData::ReadPakOrDiskBytes(file.wstring(), bytes));
        CHECK(SeasonData::OpenReadPakOrDisk(file.wstring().c_str()) == nullptr);
    }
    for (const auto& file : staysLoose)
    {
        CAPTURE(file.generic_string());
        CHECK_FALSE(SeasonData::IsHiddenByPak(file.wstring()));
        CHECK(SeasonData::ReadPakOrDiskBytes(file.wstring(), bytes));
        std::FILE* const opened = SeasonData::OpenReadPakOrDisk(file.wstring().c_str());
        REQUIRE(opened != nullptr);
        std::fclose(opened);
    }
    // The same files as the game names them, and around the check with "..".
    CHECK(SeasonData::IsHiddenByPak(L"Data\\Item\\removed.bmd"));
    CHECK(SeasonData::IsHiddenByPak((root / "Data" / "TexturePacks" / ".." / "Item" / "sword.bmd").wstring()));
    CHECK_FALSE(SeasonData::IsHiddenByPak(L"Data\\Macro.txt"));
    // A file outside the client folder is none of the pak's business (a system font, a developer's overlay).
    const TempFolder other;
    WriteFile(other.path / "fonts" / "arial.ttf");
    CHECK_FALSE(SeasonData::IsHiddenByPak((other.path / "fonts" / "arial.ttf").wstring()));
    CHECK(SeasonData::ReadPakOrDiskBytes((other.path / "fonts" / "arial.ttf").wstring(), bytes));
}
