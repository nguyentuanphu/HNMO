#include "stdafx.h"

#include "doctest.h"

#include "TestModelSlots.h"

#include "Core/Globals/_enum.h"
#include "Data/DataHandler/ItemData/ItemModelLoader.h"
#include "Data/GameData/EffectData/GlowColorList.h"
#include "Data/GameData/ItemData/ItemModelDatabase.h"
#include "Data/GameData/ItemData/ItemModelSlots.h"
#include "Data/GameData/ItemData/ItemType.h"
#include "Data/GameData/ItemData/SeasonItemModelFiles.h"
#include "Data/SeasonData/SeasonDataRoot.h"
#include "Render/Models/ZzzBMD.h"
#include "Render/Textures/TextureFailure.h"

#include <algorithm>
#include <chrono>
#include <filesystem>
#include <string>
#include <vector>

using namespace Data::Items;

// The items whose model only Season 9 has (Data/GameData/ItemData/SeasonItemModelFiles.h): how their files are
// named for the desktop client, and how the loader leaves them empty in Season 6.3 and opens them in Season 9.
namespace
{
const std::filesystem::path DataDirectory = MU_TEST_DATA_DIR;
const std::filesystem::path ClientDirectory = DataDirectory.parent_path();
// A Season 9 item model in the repository's Data_S9 (Item/asura.bmd, the item (0,30)).
constexpr const char* SeasonModelName = "asura.bmd";
constexpr int SeasonModelGroup = 0;
constexpr int SeasonModelNumber = 30;

// In this test program a texture error fails the test instead of opening the game's message box.
[[maybe_unused]] const bool TextureErrorsFailTheTest = []
{
    Render::Textures::SetTextureErrorCollector(
        [](const std::string& message)
        {
            INFO(message);
            CHECK(false);
        });
    return true;
}();
} // namespace

TEST_CASE("A Season 9 item model file is named as the desktop client keeps it in Data_S9 [data][items]")
{
    using namespace SeasonModels;
    CHECK(IsSeasonNineModelFile("Data/s9/Item/asura.bmd"));
    CHECK(IsSeasonNineModelFile("data\\S9\\Item\\ArmorMale56.bmd"));
    CHECK_FALSE(IsSeasonNineModelFile("Data/Item/Sword01.bmd"));
    CHECK_FALSE(IsSeasonNineModelFile("Data/s9"));
    CHECK_FALSE(IsSeasonNineModelFile("Data/s90/Item/x.bmd"));
    CHECK_FALSE(IsSeasonNineModelFile("s9/Item/x.bmd"));

    CHECK(ToClientModelFile("Data/s9/Item/asura.bmd") == "Data/Item/asura.bmd");
    CHECK(ToClientModelFile("data\\S9\\Item\\x.bmd") == "data\\Item\\x.bmd");
    CHECK(ToClientModelFile("Data/Player/ArmorMale01.bmd") == "Data/Player/ArmorMale01.bmd");
}

TEST_CASE("A Season 9 item model's textures are also looked for in its folder's Texture folder [data][items]")
{
    using namespace SeasonModels;
    CHECK(ToClientTextureFolders({"s9/Item"}) == std::vector<std::string>{"Item", "Item/Texture"});
    CHECK(ToClientTextureFolders({"Item", "Player"}) == std::vector<std::string>{"Item", "Player"});
    // A folder already listed is not listed again.
    CHECK(ToClientTextureFolders({"s9/Item", "Item", "S9/item"}) == std::vector<std::string>{"Item", "Item/Texture"});
    CHECK(ToClientTextureFolders({}).empty());
}

namespace
{
// A working folder with a Data_S9 that has one Season 9 item model and no textures, the item model database
// with that item, and the game's model slots. Season 6.3 and the client's season folder again at the end.
class SeasonItemModelFixture
{
public:
    explicit SeasonItemModelFixture(int number = SeasonModelNumber,
                                    const std::vector<std::string>& modelNames = {SeasonModelName})
        : m_number(number)
    {
        std::filesystem::remove_all(m_folder);
        std::filesystem::create_directories(m_folder / "Data_S9" / "Item");
        for (const std::string& name : modelNames)
        {
            std::filesystem::copy_file(ClientDirectory / "Data_S9" / "Item" / name,
                                       m_folder / "Data_S9" / "Item" / name);
        }
        m_previousFolder = std::filesystem::current_path();
        std::filesystem::current_path(m_folder);
        Data::SeasonData::SetSeasonRootFolder("Data_S9");

        ItemModelDefinition model;
        model.group = SeasonModelGroup;
        model.number = number;
        model.file = "Data/s9/Item/" + modelNames.front();
        model.textureFolders = {"s9/Item"};
        g_ItemModelDatabase.Build(std::vector<ItemModelDefinition>{model}, Data::Effects::GlowColorList{});
    }

    ~SeasonItemModelFixture()
    {
        g_ItemModelDatabase.Build({}, Data::Effects::GlowColorList{});
        ModelLoader::TakeProblemMessage();
        Data::SeasonData::SetActiveSeason(Data::SeasonData::Season::SeasonSix);
        std::filesystem::current_path(m_previousFolder);
        Data::SeasonData::SetSeasonRootFolder("Data_S9");
        std::error_code ignored;
        std::filesystem::remove_all(m_folder, ignored);
    }

    SeasonItemModelFixture(const SeasonItemModelFixture&) = delete;
    SeasonItemModelFixture& operator=(const SeasonItemModelFixture&) = delete;

    const BMD& Slot() const
    {
        return Models[ToModelSlot(MakeItemType(SeasonModelGroup, m_number))];
    }

private:
    int m_number;
    std::filesystem::path m_folder =
        std::filesystem::temp_directory_path() /
        ("mu_season_item_models_" + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    std::filesystem::path m_previousFolder;
    TestModelSlots m_slots;
};

bool HasFileProblem(const std::vector<ItemModelProblem>& problems)
{
    for (const ItemModelProblem& problem : problems)
    {
        if (problem.type == ItemModelProblemType::ModelFileMissing ||
            problem.type == ItemModelProblemType::PackModelFileMissing)
        {
            return true;
        }
    }
    return false;
}
} // namespace

TEST_CASE("In Season 6.3 a Season 9 item model stays unopened and is no problem [data][items]")
{
    const SeasonItemModelFixture fixture;
    ModelLoader::OpenModels({});
    CHECK(fixture.Slot().NumMeshs == 0);
    CHECK(ModelLoader::TakeProblemMessage().empty());

    const ModelLoader::SeasonNineModelsReport report = ModelLoader::OpenSeasonNineModels({});
    CHECK(report.items == 1);
    CHECK(report.opened == 0);
    CHECK(report.problems.empty());
    CHECK(fixture.Slot().NumMeshs == 0);
}

TEST_CASE("Entering Season 9 opens a Season 9 item model from Data_S9 and leaving it empties the slot [data][items]")
{
    const SeasonItemModelFixture fixture;
    ModelLoader::OpenModels({});

    Data::SeasonData::SetActiveSeason(Data::SeasonData::Season::SeasonNine);
    const ModelLoader::SeasonNineModelsReport opened = ModelLoader::OpenSeasonNineModels({});
    CHECK(opened.items == 1);
    CHECK(opened.opened == 1);
    CHECK_FALSE(HasFileProblem(opened.problems));
    CHECK(fixture.Slot().NumMeshs > 0);

    Data::SeasonData::SetActiveSeason(Data::SeasonData::Season::SeasonSix);
    const ModelLoader::SeasonNineModelsReport left = ModelLoader::OpenSeasonNineModels({});
    CHECK(left.opened == 0);
    CHECK(fixture.Slot().NumMeshs == 0);

    // A second visit opens it again.
    Data::SeasonData::SetActiveSeason(Data::SeasonData::Season::SeasonNine);
    CHECK(ModelLoader::OpenSeasonNineModels({}).opened == 1);
    CHECK(fixture.Slot().NumMeshs > 0);
}

TEST_CASE("A Season 9 item model missing in Data_S9 is a pack model problem in Season 9 [data][items]")
{
    const SeasonItemModelFixture fixture;
    std::filesystem::remove(std::filesystem::path("Data_S9") / "Item" / SeasonModelName);
    Data::SeasonData::SetSeasonRootFolder("Data_S9");
    Data::SeasonData::SetActiveSeason(Data::SeasonData::Season::SeasonNine);

    const ModelLoader::SeasonNineModelsReport report = ModelLoader::OpenSeasonNineModels({});
    CHECK(report.opened == 0);
    REQUIRE(report.problems.size() == 1);
    CHECK(report.problems.front().type == ItemModelProblemType::PackModelFileMissing);
    CHECK(fixture.Slot().NumMeshs == 0);
}

TEST_CASE("The Season 9 glove's models for the hands come and go with the glove [data][items]")
{
    const SeasonItemModelFixture fixture(GetItemNumber(ITEM_FRICK_LARGE_GLOVE),
                                         {"PrickleGlove.bmd", "PrickleGlove_left.bmd", "PrickleGlove_right.bmd"});
    ModelLoader::OpenModels({});
    CHECK(Models[MODEL_SWORD_38_LEFT].NumMeshs == 0);

    Data::SeasonData::SetActiveSeason(Data::SeasonData::Season::SeasonNine);
    const ModelLoader::SeasonNineModelsReport opened = ModelLoader::OpenSeasonNineModels({});
    CHECK_FALSE(HasFileProblem(opened.problems));
    CHECK(fixture.Slot().NumMeshs > 0);
    CHECK(Models[MODEL_SWORD_38_LEFT].NumMeshs > 0);
    CHECK(Models[MODEL_SWORD_38_RIGHT].NumMeshs > 0);
    // The folder has no textures: each hand reports its own, like the glove, and no message box opens.
    const auto missing = std::count_if(
        opened.problems.begin(), opened.problems.end(),
        [](const ItemModelProblem& problem) { return problem.type == ItemModelProblemType::TextureMissing; });
    CHECK(missing == fixture.Slot().NumMeshs + Models[MODEL_SWORD_38_LEFT].NumMeshs +
                         Models[MODEL_SWORD_38_RIGHT].NumMeshs);

    Data::SeasonData::SetActiveSeason(Data::SeasonData::Season::SeasonSix);
    ModelLoader::OpenSeasonNineModels({});
    CHECK(Models[MODEL_SWORD_38_LEFT].NumMeshs == 0);
    CHECK(Models[MODEL_SWORD_38_RIGHT].NumMeshs == 0);
}
