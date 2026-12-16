#include <chrono>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <string>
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

TEST_CASE("packaged game/ subfolder resolves working directory to parent client/ beside Data/hnmo.pak [data][season_data]")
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

    // Dev build folder (e.g. Release/) without ../Data/hnmo.pak stays in the executable folder.
    const auto releaseDir = root.path / "out" / "Release";
    std::filesystem::create_directories(releaseDir);
    CHECK(SeasonData::ResolveWorkingDirectory(releaseDir) == releaseDir);

    // A game/ folder that already carries its own ./Data/hnmo.pak stays put.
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
