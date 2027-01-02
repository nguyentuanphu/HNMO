#include "stdafx.h"

#include <doctest.h>
#include "UI/RmlBridge/ThemeInheritance.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "Camera/CameraMove.h"
#include "Data/SeasonData/HnmoPak.h"
#include "Data/SeasonData/SeasonDataRoot.h"

#include <array>
#include <chrono>
#include <cstring>
#include <fstream>
#include <regex>
#include <span>
#include <string_view>

using UI::RmlBridge::ThemeInheritance;
using UI::RmlBridge::ResolveThemeResource;
using UI::RmlBridge::StackingDepthForDocument;
using UI::RmlBridge::ThemedStackingDepth;

namespace
{
struct ThemeFiles
{
    std::filesystem::path temporary = std::filesystem::temp_directory_path() /
        ("mu_theme_inheritance_" + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    std::filesystem::path root = temporary / "Data/Interface/RmlUi/themes";
    ~ThemeFiles() { std::filesystem::remove_all(temporary); }
    void Write(const std::string& path, const std::string& contents) const
    {
        std::filesystem::create_directories((root / path).parent_path());
        std::ofstream(root / path, std::ios::binary) << contents;
    }
};
}

TEST_CASE("theme chains merge settings and replace files from child to ancestor [ui][rml-theme]")
{
    ThemeFiles files;
    files.Write("base/theme.ini", "[Capabilities]\nNativeTextSize=1\n[Fonts]\nbody=fonts/body.ttf\n");
    files.Write("base/tokens.ini", "[Tokens]\naccent=red\nmuted=gray\n");
    files.Write("base/base.rcss", "base");
    files.Write("base/panel.rcss", "parent");
    files.Write("middle/theme.ini", "[Theme]\nBase=base\n");
    files.Write("child/theme.ini", "\xef\xbb\xbf[THEME]\nbase=\"MIDDLE\"\n[Capabilities]\nNativeTextSize=0\n");
    files.Write("child/tokens.ini", "[Tokens]\naccent=blue\n");
    files.Write("child/panel.rcss", "child");
    const ThemeInheritance theme(files.root / "child");
    REQUIRE(theme.IsValid());
    CHECK(theme.Directories().size() == 3);
    REQUIRE(theme.GetSetting("Tokens", "accent"));
    CHECK(theme.GetSetting("Tokens", "accent")->value == "blue");
    CHECK(theme.GetSetting("Tokens", "muted")->value == "gray");
    CHECK(theme.GetSetting("Capabilities", "NativeTextSize")->value == "0");
    CHECK(theme.GetSetting("Fonts", "body")->directory == files.root / "base");
    // Section and key in any case; a key no theme of the chain has is none. GetSetting gives what Section() has.
    CHECK(theme.GetSetting("TOKENS", "Accent")->value == "blue");
    CHECK_FALSE(theme.GetSetting("Tokens", "missing"));
    CHECK_FALSE(theme.GetSetting("Missing", "accent"));
    for (const auto& [key, setting] : theme.Section("Tokens"))
    {
        CAPTURE(key);
        REQUIRE(theme.GetSetting("Tokens", key));
        CHECK(theme.GetSetting("Tokens", key)->value == setting.value);
        CHECK(theme.GetSetting("Tokens", key)->directory == setting.directory);
    }
    CHECK(theme.ResolveFile("base.rcss") == files.root / "base/base.rcss");
    CHECK(theme.ResolveFile("panel.rcss") == files.root / "child/panel.rcss");
    CHECK_FALSE(theme.ResolveFile("../base/base.rcss"));
    CHECK_FALSE(theme.ResolveFile(files.root / "base/base.rcss"));
}

TEST_CASE("invalid ancestry fails without partial settings or file fallback [ui][rml-theme]")
{
    ThemeFiles files;
    files.Write("a/theme.ini", "[Theme]\nBase=b\n");
    files.Write("b/theme.ini", "[Theme]\nBase=a\n");
    files.Write("a/base.rcss", "exists");
    CHECK_FALSE(ThemeInheritance(files.root / "a").IsValid());
    CHECK_FALSE(ThemeInheritance(files.root / "a").ResolveFile("base.rcss"));
    CHECK(ThemeInheritance(files.root / "a").Section("Theme").empty());
    CHECK_FALSE(ThemeInheritance(files.root / "a").GetSetting("Theme", "Base"));
    files.Write("b/theme.ini", "[Theme]\nBase=b\n");
    CHECK_FALSE(ThemeInheritance(files.root / "b").IsValid());
    files.Write("b/theme.ini", "[Theme]\nBase=missing\n");
    CHECK_FALSE(ThemeInheritance(files.root / "a").IsValid());
    files.Write("b/theme.ini", "[Theme]\nBase=../a\n");
    CHECK_FALSE(ThemeInheritance(files.root / "b").IsValid());
    CHECK_FALSE(ThemeInheritance::IsValidName("../a"));
    CHECK_FALSE(ThemeInheritance::IsValidName("a/b"));
}

TEST_CASE("inherited images resolve container files but keep logical extensions [ui][rml-theme]")
{
    ThemeFiles files;
    files.Write("base/theme.ini", "");
    files.Write("base/images/panel.OZT", "image");
    files.Write("base/images/photo.OZJ", "image");
    files.Write("child/theme.ini", "[Theme]\nBase=base\n");
    const auto virtualImage = files.root / "child/images/panel.tga";
    CHECK(ResolveThemeResource(virtualImage.generic_string(), true) == (files.root / "base/images/panel.tga").generic_string());
    CHECK(ResolveThemeResource((files.root / "child/images/photo.jpg").generic_string(), true) ==
          (files.root / "base/images/photo.jpg").generic_string());
    files.Write("child/images/panel.OZT", "override");
    CHECK(ResolveThemeResource(virtualImage.generic_string(), true) == virtualImage.generic_string());
    CHECK(ResolveThemeResource("Data/Interface/ordinary.tga", true) == "Data/Interface/ordinary.tga");
}

TEST_CASE("a theme restacks documents through [Stacking], inherited like any setting [ui][rml-theme]")
{
    ThemeFiles files;
    files.Write("base/theme.ini", "[Stacking]\nchat_input.rml=10.65\nchat_log.rml=over\nmain_frame_top.rml=nan\ntooltip.rml=inf\n");
    files.Write("child/theme.ini", "[Theme]\nBase=base\n");
    const ThemeInheritance theme(files.root / "child");
    REQUIRE(theme.IsValid());
    const auto input = ThemedStackingDepth(theme, "chat_input.rml");
    REQUIRE(input);
    CHECK(*input == doctest::Approx(10.65f));
    // Not listed, not a number, or not finite: the stacking table's depth.
    CHECK(ThemedStackingDepth(theme, "main_frame.rml") == StackingDepthForDocument("main_frame.rml"));
    CHECK(ThemedStackingDepth(theme, "chat_log.rml") == StackingDepthForDocument("chat_log.rml"));
    CHECK(ThemedStackingDepth(theme, "main_frame_top.rml") == StackingDepthForDocument("main_frame_top.rml"));
    CHECK(ThemedStackingDepth(theme, "tooltip.rml") == StackingDepthForDocument("tooltip.rml"));
    CHECK_FALSE(ThemedStackingDepth(theme, "no_such_document.rml"));
}

TEST_CASE("the classic theme stacks its chat input over the HUD and under the tooltips [ui][rml-theme]")
{
    const ThemeInheritance classic(std::filesystem::path(MU_RMLUI_DIR) / "themes/classic");
    REQUIRE(classic.IsValid());
    const auto input = ThemedStackingDepth(classic, "chat_input.rml");
    REQUIRE(input);
    CHECK(*input > *StackingDepthForDocument("main_frame.rml"));
    // Over the command windows it can overlap, never at their depth (equal depths order by focus).
    CHECK(*input > *StackingDepthForDocument("command_window.rml"));
    CHECK(*input > *StackingDepthForDocument("chat_command.rml"));
    CHECK(*input < *StackingDepthForDocument("option_window.rml"));
    CHECK(*input < *StackingDepthForDocument("tooltip.rml"));
    // The HUD keeps its own depth, over the windows, so the skill list beside them stays reachable.
    CHECK(ThemedStackingDepth(classic, "main_frame.rml") == StackingDepthForDocument("main_frame.rml"));

    const ThemeInheritance legacy(std::filesystem::path(MU_RMLUI_DIR) / "themes/legacy");
    REQUIRE(legacy.IsValid());
    CHECK(ThemedStackingDepth(legacy, "chat_input.rml") == StackingDepthForDocument("chat_input.rml"));
}

TEST_CASE("pak-only themes resolve ThemeInheritance, GetThemeDisplayName, and ReadThemedMarkup without loose files "
          "[ui][rml-theme]")
{
    struct ScopedPak
    {
        explicit ScopedPak(Data::SeasonData::HnmoPak pak) { Data::SeasonData::SetPakForTests(std::move(pak)); }
        ~ScopedPak() { Data::SeasonData::ResetPakForTests(); }
    };

    const ThemeFiles tempDir;
    std::filesystem::create_directories(tempDir.temporary);
    const auto oldCwd = std::filesystem::current_path();
    std::filesystem::current_path(tempDir.temporary);
    struct RestoreCwd
    {
        std::filesystem::path prev;
        ~RestoreCwd() { std::filesystem::current_path(prev); }
    } restoreCwd{oldCwd};

    // Only entries inside hnmo.pak exist; Data/Interface/RmlUi does NOT exist in tempDir.
    const ScopedPak scopedPak(Data::SeasonData::HnmoPak::CreateFromEntriesForTests({
        {"Data/Interface/RmlUi/themes/pakbase/theme.ini", "[Meta]\nDisplayName=Pak Legacy\n[Capabilities]\nNativeTextSize=1\n"},
        {"Data/Interface/RmlUi/themes/pakbase/base.rcss", "body {}"},
        {"Data/Interface/RmlUi/themes/pakbase/server_select.rml", "<rml>pakbase-server-select</rml>"},
        {"Data/Interface/RmlUi/themes/pakchild/theme.ini", "[Theme]\nBase=pakbase\n[Meta]\nDisplayName=\"Pak Modern\"\n"},
        {"Data/Interface/RmlUi/themes/pakchild/base.rcss", "body {}"},
        {"Data/Interface/RmlUi/fallback_only.rml", "<rml>pak-fallback</rml>"},
    }));

    const ThemeInheritance chain(std::filesystem::path("Data/Interface/RmlUi/themes/pakchild"));
    REQUIRE(chain.IsValid());
    CHECK(chain.Directories().size() == 2);
    CHECK(chain.GetSetting("Capabilities", "NativeTextSize")->value == "1");
    CHECK(UI::RmlBridge::ThemeExists("pakbase"));
    CHECK(UI::RmlBridge::ThemeExists("pakchild"));
    CHECK_FALSE(UI::RmlBridge::ThemeExists("nonexistent_pak_theme"));
    CHECK(UI::RmlBridge::GetThemeDisplayName("pakbase") == "Pak Legacy");
    CHECK(UI::RmlBridge::GetThemeDisplayName("pakchild") == "Pak Modern");

    const auto themed = UI::RmlBridge::ReadThemedMarkup(
        "Data/Interface/RmlUi/themes/pakchild/server_select.rml",
        "Data/Interface/RmlUi/server_select.rml");
    REQUIRE(themed.has_value());
    CHECK(*themed == "<rml>pakbase-server-select</rml>");

    const auto fallback = UI::RmlBridge::ReadThemedMarkup(
        "Data/Interface/RmlUi/themes/pakchild/fallback_only.rml",
        "Data/Interface/RmlUi/fallback_only.rml");
    REQUIRE(fallback.has_value());
    CHECK(*fallback == "<rml>pak-fallback</rml>");
}

struct AllowedDiskIo
{
    const char* relPath;
    const char* snippet;
    const char* reason;
};

void AuditDiskIoInDirectories(
    const std::filesystem::path& sourceRoot,
    std::span<const char* const> subDirs,
    std::span<const AllowedDiskIo> allowlist)
{
    REQUIRE(std::filesystem::is_directory(sourceRoot));

    const std::regex ioRegex(
        R"(\b(std::ifstream|std::ofstream|std::fstream|fopen|_wfopen|CreateFile[AW]?|GetPrivateProfile\w+|WritePrivateProfile\w+|filesystem::exists|is_directory|is_regular_file|directory_iterator|recursive_directory_iterator)\b)");

    std::vector<std::string> unexpected;
    std::vector<bool> seen(allowlist.size(), false);

    for (const char* subDir : subDirs)
    {
        const auto root = sourceRoot / subDir;
        REQUIRE(std::filesystem::is_directory(root));
        for (const auto& entry : std::filesystem::recursive_directory_iterator(root))
        {
            if (!entry.is_regular_file())
                continue;
            const std::string ext = entry.path().extension().string();
            if (ext != ".h" && ext != ".hpp" && ext != ".c" && ext != ".cc" && ext != ".cpp" && ext != ".inl")
                continue;

            std::ifstream in(entry.path());
            REQUIRE(in.good());
            const std::string relPath = std::filesystem::relative(entry.path(), sourceRoot).generic_string();
            std::string line;
            int lineNum = 0;
            bool inBlockComment = false;
            while (std::getline(in, line))
            {
                ++lineNum;
                std::string code;
                code.reserve(line.size());
                for (std::size_t i = 0; i < line.size(); ++i)
                {
                    if (inBlockComment)
                    {
                        if (i + 1 < line.size() && line[i] == '*' && line[i + 1] == '/')
                        {
                            inBlockComment = false;
                            ++i;
                        }
                        continue;
                    }
                    if (i + 1 < line.size() && line[i] == '/' && line[i + 1] == '/')
                        break;
                    if (i + 1 < line.size() && line[i] == '/' && line[i + 1] == '*')
                    {
                        inBlockComment = true;
                        ++i;
                        continue;
                    }
                    code.push_back(line[i]);
                }

                if (!std::regex_search(code, ioRegex))
                    continue;

                bool allowed = false;
                for (std::size_t idx = 0; idx < allowlist.size(); ++idx)
                {
                    if (relPath == allowlist[idx].relPath && code.find(allowlist[idx].snippet) != std::string::npos)
                    {
                        seen[idx] = true;
                        allowed = true;
                        break;
                    }
                }
                if (!allowed)
                {
                    const auto first = code.find_first_not_of(" \t\r\n");
                    const std::string trimmed = first == std::string::npos ? std::string() : code.substr(first);
                    unexpected.push_back(relPath + ":" + std::to_string(lineNum) + ": " + trimmed);
                }
            }
        }
    }

    for (const std::string& hit : unexpected)
    {
        FAIL_CHECK("Un-vetted disk I/O: " << hit);
    }
    CHECK(unexpected.empty());

    for (std::size_t idx = 0; idx < allowlist.size(); ++idx)
    {
        if (!seen[idx])
        {
            FAIL_CHECK("Unused allowlist entry: " << std::string_view(allowlist[idx].relPath)
                                                  << " :: " << std::string_view(allowlist[idx].snippet));
        }
        CHECK(seen[idx]);
    }
}

TEST_CASE("UI and Render contain no un-vetted disk-only file or directory reads [ui][rml-theme]")
{
    static constexpr std::array<AllowedDiskIo, 33> kAllowlist{{
        {"UI/RmlBridge/RmlTheme.cpp", "std::ifstream file(*base, std::ios::binary);", "pak-guarded above via PakContains"},
        {"UI/RmlBridge/RmlTheme.cpp", "std::filesystem::directory_iterator(themesDir, ec)", "pak-guarded below via ListPakSubdirectories"},
        {"UI/RmlBridge/RmlTheme.cpp", "!entry.is_directory()", "inside DiscoverAvailableThemes loop with pak fallback"},
        {"UI/RmlBridge/ThemeFonts.cpp", "std::filesystem::is_regular_file(path, error)", "pak-guarded via PakContains"},
        {"UI/RmlBridge/ThemeInheritance.cpp", "MuResolvePath(path.string().c_str())", "dev fallback path only; ReadPakOrDiskBytes primary"},
        {"UI/RmlBridge/ThemeInheritance.cpp", "std::filesystem::is_regular_file(path, error)", "system font check and pak-fallback path"},
        {"UI/RmlBridge/ThemeInheritance.cpp", "std::filesystem::is_directory(directory, error)", "pak-guarded via PakDirectoryExists"},
        {"Render/Look/LookFileSystem.cpp", "std::filesystem::exists(path, error)", "pak-guarded via PakContains"},
        {"Render/Look/LookFileSystem.cpp", "std::ofstream file(path, std::ios::binary | std::ios::trunc);", "write-only export path"},
        {"Render/Models/SMD.cpp", "_wfopen(FileName, L\"rb\")", "legacy dev SMD importer"},
        {"Render/Models/ZzzBMD.cpp", "_wfopen(ModelName, L\"wb\")", "write-only BMD save"},
        {"Render/Renderer/MuRendererSDLGpu.cpp", "std::filesystem::exists(cmakePath, cmakeExistsError)",
         "developer CMake shader build fallback"},
        {"Render/Sprites/GlobalBitmap.cpp", "std::ifstream input(srcPath, std::ios::binary);", "screenshot/user conversion helper"},
        {"Render/Sprites/GlobalBitmap.cpp", "std::ofstream output(destPath, std::ios::binary);", "screenshot/user conversion helper"},
        {"Render/Sprites/GlobalBitmapLoad.cpp", "ReadTextureFile(std::ifstream input", "TexturePack loose-file helper; originals use ReadPakOrDiskBytes"},
        {"Render/Sprites/GlobalBitmapLoad.cpp", "ReadTextureFile(std::ifstream(*copy, std::ios::binary)", "reads user TexturePack override file"},
        {"Render/Sprites/GlobalBitmapLoad.cpp", "std::filesystem::is_regular_file(targetFile, missing)", "pak-guarded via PakContains on same line"},
        {"Render/Sprites/GlobalBitmapLoad.cpp", "std::filesystem::exists(Render::Sprites::NarrowBitmapPath(path), error)", "pak-guarded via PakContains"},
        {"Render/Sprites/GlobalBitmapLoad.cpp", "!std::filesystem::is_directory(root, error)", "checks user TexturePacks/<name> directory"},
        {"Render/Terrain/ZzzLodTerrain.cpp", "_wfopen(FileName, L\"wb\")", "write-only map/terrain save"},
        {"Render/Terrain/ZzzLodTerrain.cpp", "_wfopen(FileName, L\"rb\")", "dev map encrypt helper"},
        {"Render/Terrain/ZzzLodTerrain.cpp", "_wfopen(name, L\"rb\")", "dev terrain lookup check"},
        {"Render/Terrain/ZzzLodTerrain.cpp", "_wfopen(name, L\"wb\")", "write-only terrain export"},
        {"Render/Text/SdlTtfFontSet.cpp", "std::filesystem::exists(path)", "OS system font fallback paths"},
        {"Render/Textures/TexturePack.cpp", "!entry.is_directory(error)", "lists user TexturePacks directory"},
        {"Render/Textures/TexturePack.cpp", "std::filesystem::directory_iterator it(folder, error)", "lists user TexturePacks directory"},
        {"Render/Textures/TexturePackFiles.cpp", "std::filesystem::recursive_directory_iterator it(root", "lists user TexturePacks directory"},
        {"Render/Textures/TexturePackFiles.cpp", "!it->is_regular_file(typeError)", "lists user TexturePacks directory"},
        {"Render/Textures/ZzzTexture.cpp", "_wfopen(filename, L\"wb\")", "write-only texture export"},
        {"Render/Textures/ZzzTexture.cpp", "_wfopen(saveFileName.c_str(), L\"wb\")", "write-only texture export"},
        {"UI/QoL/EventsTimetableWindow.cpp", "std::ofstream out(tmpPath, std::ios::binary | std::ios::trunc);", "write-only reminder persistence"},
        {"UI/QoL/EventsTimetableWindow.cpp", "std::ifstream in(filePath, std::ios::binary);", "user reminder persistence file"},
        {"UI/Hnmo/HnmoGroup3Windows.cpp", "std::filesystem::exists(remindersPath, ec)", "user event reminder persistence file beside client.ini"},
    }};

    const std::filesystem::path sourceRoot(MU_CLIENT_SOURCE_DIR);
    static constexpr std::array<const char*, 2> kDirs{"UI", "Render"};
    AuditDiskIoInDirectories(sourceRoot, kDirs, kAllowlist);

    auto readFile = [&](const char* rel) {
        std::ifstream f(sourceRoot / rel);
        REQUIRE(f.good());
        return std::string((std::istreambuf_iterator<char>(f)), std::istreambuf_iterator<char>());
    };
    CHECK(readFile("UI/HUD/MasterLevel.cpp").find("ReadPakOrDiskBytes") != std::string::npos);
    CHECK(readFile("Render/PostProcessing/ColorGradingTable.cpp").find("ReadPakOrDiskBytes") != std::string::npos);
    CHECK(readFile("UI/RmlBridge/ThemeInheritance.cpp").find("PakDirectoryExists") != std::string::npos);
    CHECK(readFile("UI/RmlBridge/RmlTheme.cpp").find("ListPakSubdirectories") != std::string::npos);
    CHECK(readFile("Render/Sprites/GlobalBitmapLoad.cpp").find("PakContains") != std::string::npos);
}

TEST_CASE("Scenes, World, Camera, Audio, Engine, and Data contain no un-vetted disk-only reads [ui][rml-theme]")
{
    static constexpr std::array<AllowedDiskIo, 43> kAllowlist{{
        {"Camera/CameraMove.cpp", "Core::Utilities::FileHandle fileHandle(_wfopen(filename.c_str(), L\"wb\"));", "write-only camera walk save"},
        {"Engine/Object/ZzzObject.cpp", "_wfopen(FileName, L\"wb\")", "write-only object save"},
        {"Engine/Object/ZzzObject.cpp", "_wfopen(FileName, L\"rb\")", "dev encrypt-in-place helper"},
        {"Engine/Object/ZzzObject.cpp", "_wfopen(FileName, L\"wt\")", "write-only dev export"},
        {"Engine/Object/ZzzOpenData.cpp", "FILE* fp = _wfopen(FileName, L\"wt\");", "write-only SaveMacro user file"},
        {"Engine/Object/ZzzOpenData.cpp", "FILE* fp = _wfopen(FileName, L\"rt\");", "reads user macro.txt beside client"},
        {"Data/DataHandler/CommonDataSaver.inl", "_wfopen(config.fileName, L\"rb\")", "dev save backup copy"},
        {"Data/DataHandler/CommonDataSaver.inl", "_wfopen(config.fileName, L\"wb\")", "write-only save helper"},
        {"Data/DataHandler/ItemData/ItemDataExportAsCSV.cpp", "_wfopen(fileName, L\"w\")", "write-only CSV export"},
        {"Data/DataHandler/ItemData/ItemDataExportS6E3.cpp", "_wfopen(fileName, L\"wb\")", "write-only BMD export"},
        {"Data/DataHandler/ItemData/ItemJsonStorage.cpp", "std::filesystem::directory_iterator(directory, error)", "pak-guarded below via ListPakFiles"},
        {"Data/DataHandler/ItemData/ItemJsonStorage.cpp", "entry.is_regular_file()", "inside FindJsonFiles with pak fallback"},
        {"Data/DataHandler/ItemData/ItemJsonStorage.cpp", "Data::SeasonData::IsHiddenByPak(file.wstring()) || !std::filesystem::exists(file, error)", "pak-guarded via PakContains and IsHiddenByPak"},
        {"Data/DataHandler/ItemData/ItemJsonStorage.cpp", "std::filesystem::is_regular_file(path, ignored)", "pak-guarded above via PakContains"},
        {"Data/DataHandler/SkillData/SkillDataExportAsCSV.cpp", "_wfopen(fileName, L\"w\")", "write-only CSV export"},
        {"Data/DataHandler/SkillData/SkillDataExportS6E3.cpp", "_wfopen(fileName, L\"wb\")", "write-only BMD export"},
        {"Data/DataHandler/SoundData/SoundFolderStorage.cpp", "Data::SeasonData::IsHiddenByPak(file.wstring()) || !std::filesystem::exists(file, error)", "pak-guarded via PakContains and IsHiddenByPak"},
        {"Data/DataHandler/TextFile.cpp", "!std::filesystem::is_regular_file(path, error)", "pak-guarded above via PakContains"},
        {"Data/DataHandler/TextFile.cpp", "std::ifstream file(path, std::ios::binary);", "pak-guarded above via PakContains"},
        {"Data/DataHandler/TextFile.cpp", "std::ofstream stream(temporaryPath, std::ios::binary | std::ios::trunc);", "write-only atomic save"},
        {"Data/GameConfig/GameConfig.cpp", "GetPrivateProfileStringW(", "reads user client.ini"},
        {"Data/GameConfig/GameConfig.cpp", "GetPrivateProfileIntW(", "reads user client.ini"},
        {"Data/GameConfig/GameConfig.cpp", "WritePrivateProfileStringW(", "writes user client.ini"},
        {"Data/GameConfig/PersonalTuning.cpp", "std::ifstream stream(file, std::ios::binary);", "reads user config file"},
        {"Data/GameConfig/PersonalTuning.cpp", "std::ofstream stream(file, std::ios::binary | std::ios::trunc);", "write-only user config"},
        {"Data/GameConfig/PersonalTuning.cpp", "std::filesystem::exists(file, error)", "checks user config file"},
        {"Data/GameConfig/PersonalTuning.cpp", "!std::filesystem::is_directory(temporary, ignored)", "checks user temp directory"},
        {"Data/GameData/ItemData/ItemJsonCommon.cpp", "!std::filesystem::is_regular_file(path, error)", "pak-guarded above via PakContains"},
        {"Data/GameData/ItemData/ItemJsonCommon.cpp", "std::ifstream file(path, std::ios::binary);", "pak-guarded above via PakContains"},
        {"Data/GameData/MapData/LookProfile.cpp", "(!std::filesystem::exists(file, error) && !error)", "pak-guarded via PakContains and IsHiddenByPak"},
        {"Data/GameData/ModelData/ModelFiles.cpp", "std::filesystem::is_regular_file(path, error)", "pak-guarded above via PakContains"},
        {"Data/GameData/ModelData/ModelFiles.cpp", "!std::filesystem::is_directory(overlayData, error)", "dev overlay folder check"},
        {"Data/GameData/MonsterData/MonsterModelValidation.cpp", "std::filesystem::is_directory(resolved, ignored)", "pak-guarded above via PakDirectoryExists"},
        {"Data/GameData/MonsterData/MonsterModelValidation.cpp", "std::filesystem::is_regular_file(resolved, ignored)", "pak-guarded above via PakContains"},
        {"Data/SeasonData/HnmoPak.cpp", "std::filesystem::is_regular_file", "pak regular-file verification"},
        {"Data/SeasonData/HnmoPak.cpp", "std::ifstream ", "pak implementation"},
        {"Data/SeasonData/HnmoPak.cpp", "std::ifstream& in", "pak reader helper"},
        {"Data/SeasonData/HnmoPak.h", "std::ifstream stream;", "pak persistent stream"},
        {"Data/SeasonData/SeasonDataRoot.cpp", "std::filesystem::", "SeasonData implementation"},
        {"Data/SeasonData/SeasonDataRoot.cpp", "top->is_directory(typeError)", "SeasonData season-folder enumeration"},
        {"Data/SeasonData/SeasonDataRoot.cpp", "it->is_regular_file(fileError)", "SeasonData season-folder enumeration"},
        {"Data/SeasonData/SeasonDataRoot.cpp", "CreateFileW(", "SeasonData disk fallback"},
        {"Data/SeasonData/SeasonDataRoot.cpp", "_wfopen(", "SeasonData disk fallback"},
    }};
    static constexpr std::array<AllowedDiskIo, 9> kMoreAllowlist{{
        {"Data/GameConfig/ClientConfigPath.cpp", "std::ifstream in(file, std::ios::binary);", "reads legacy config.ini / verifies client.ini migration"},
        {"Data/GameConfig/ClientConfigPath.cpp", "CreateFileW", "writes unique exclusive temp file for client.ini migration"},
        {"Data/GameConfig/ClientConfigPath.cpp", "std::filesystem::is_regular_file(", "checks legacy config.ini beside client"},
        {"Data/GameConfig/ClientConfigPath.cpp", "std::filesystem::exists(targetPath, existsError)", "checks user client.ini before migration"},
        {"Data/GameConfig/ClientConfigPath.cpp", "std::filesystem::exists(quarantinePath, qExistsError)", "avoids overwriting existing file when quarantining corrupt client.ini"},
        {"Data/GameConfig/ClientConfigPath.cpp", "std::filesystem::exists(targetPath, postReadTargetError)", "another client migrated client.ini meanwhile"},
        {"Data/GameConfig/ClientConfigPath.cpp", "std::filesystem::exists(legacyPath, postReadLegacyError)", "another client moved config.ini meanwhile"},
        {"Data/SeasonData/SeasonDataRoot.cpp", "std::fopen(", "SeasonData disk fallback"},
        {"Data/SeasonData/SeasonDataRoot.cpp", "std::ifstream in(", "SeasonData client integrity manifest read"},
    }};
    std::vector<AllowedDiskIo> allAllowed(kAllowlist.begin(), kAllowlist.end());
    allAllowed.insert(allAllowed.end(), kMoreAllowlist.begin(), kMoreAllowlist.end());

    const std::filesystem::path sourceRoot(MU_CLIENT_SOURCE_DIR);
    static constexpr std::array<const char*, 6> kDirs{"Scenes", "World", "Camera", "Audio", "Engine", "Data"};
    AuditDiskIoInDirectories(sourceRoot, kDirs, allAllowed);

    auto readFile = [&](const char* rel) {
        std::ifstream f(sourceRoot / rel);
        REQUIRE(f.good());
        return std::string((std::istreambuf_iterator<char>(f)), std::istreambuf_iterator<char>());
    };
    CHECK(readFile("Camera/CameraMove.cpp").find("ReadPakOrDiskBytes") != std::string::npos);
    CHECK(readFile("Engine/Object/ZzzObject.cpp").find("OpenReadPakOrDisk") != std::string::npos);
    CHECK(readFile("Data/GameData/MapData/LookProfile.cpp").find("PakContains") != std::string::npos);
}

TEST_CASE("CCameraMove::LoadCameraWalkScript reads CWScript74.cws from hnmo.pak without loose files [ui][rml-theme]")
{
    struct ScopedPak
    {
        explicit ScopedPak(Data::SeasonData::HnmoPak pak) { Data::SeasonData::SetPakForTests(std::move(pak)); }
        ~ScopedPak() { Data::SeasonData::ResetPakForTests(); }
    };

    const ThemeFiles tempDir;
    std::filesystem::create_directories(tempDir.temporary);
    const auto oldCwd = std::filesystem::current_path();
    std::filesystem::current_path(tempDir.temporary);
    struct RestoreCwd
    {
        std::filesystem::path prev;
        ~RestoreCwd() { std::filesystem::current_path(prev); }
    } restoreCwd{oldCwd};

    // Build a valid CWS binary payload: signature (0x00535743), count (1), one 28-byte packed WAYPOINT.
    std::string cws(8 + 28, '\0');
    const std::uint32_t signature = 0x00535743;
    const std::uint32_t count = 1;
    const std::int32_t tileIndex = 7;
    const float camX = 100.0f;
    const float camY = 200.0f;
    const float camZ = 300.0f;
    const std::int32_t delay = 42;
    const float accel = 1.5f;
    const float dist = 1000.0f;
    std::memcpy(&cws[0], &signature, 4);
    std::memcpy(&cws[4], &count, 4);
    std::memcpy(&cws[8], &tileIndex, 4);
    std::memcpy(&cws[12], &camX, 4);
    std::memcpy(&cws[16], &camY, 4);
    std::memcpy(&cws[20], &camZ, 4);
    std::memcpy(&cws[24], &delay, 4);
    std::memcpy(&cws[28], &accel, 4);
    std::memcpy(&cws[32], &dist, 4);

    const ScopedPak scopedPak(Data::SeasonData::HnmoPak::CreateFromEntriesForTests({
        {"Data/World74/CWScript74.cws", std::move(cws)},
    }));

    CCameraMove camera;
    REQUIRE(camera.LoadCameraWalkScript(L"Data\\World74\\CWScript74.cws"));
    CHECK(camera.GetDelay(7) == 42);
    float startPos[3] = {0.f, 0.f, 0.f};
    camera.PlayCameraWalk(startPos, 1000.f);
    CHECK(camera.GetCameraWalkState() == CCameraMove::CAMERAWALK_STATE_MOVE);
}
