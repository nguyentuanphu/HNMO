#include "stdafx.h"

#include "World/MapInfra/SeasonSharedAssets.h"

#include "App/Platform/Windows/Winmain.h"
#include "Audio/DSPlaySound.h"
#include "Core/Globals/_TextureIndex.h"
#include "Core/Globals/_enum.h"
#include "Core/Math/ZzzMathLib.h"
#include "Core/Text/Utf8.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Data/DataHandler/ItemData/ItemModelLoader.h"
#include "Data/DataHandler/LoadData.h"
#include "Data/GameData/MonsterData/MonsterModelSlots.h"
#include "Data/SeasonData/SeasonDataRoot.h"
#include "Render/Items/ItemEffects.h"
#include "Render/Items/ItemRenderStyles.h"
#include "Render/Models/ZzzBMD.h"
#include "Render/Sprites/GlobalBitmap.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <cstring>
#include <memory>
#include <string>
#include <string_view>
#include <unordered_map>
#include <vector>

#ifdef _WIN32
#include <psapi.h>
#endif

namespace World::SeasonSharedAssets
{
namespace
{
std::uint64_t WorkingSet()
{
#ifdef _WIN32
    PROCESS_MEMORY_COUNTERS counters{};
    if (K32GetProcessMemoryInfo(GetCurrentProcess(), &counters, sizeof(counters)))
    {
        return counters.WorkingSetSize;
    }
#endif
    return 0;
}

// What the game set on a model after it opened it (animation speeds, the head bone, the material, ...); a
// file of the other season does not have it.
struct ModelState
{
    bool lightEnable = false;
    float specularStrength = 0.0f;
    bool contrastEnable = false;
    vec3_t bodyLight{};
    int boneHead = 0;
    std::array<int, 4> boneFoot{};
    float bodyScale = 0.0f;
    vec3_t bodyOrigin{};
    vec3_t bodyAngle{};
    float bodyHeight = 0.0f;
    char streamMesh = 0;
    char skin = 0;
    bool hideSkin = false;
    float velocity = 0.0f;
    bool lightMap = false;
    bool offLight = false;
    char billType = 0;
    unsigned int sequenceId = 0;
    struct Action
    {
        bool loop = false;
        float playSpeed = 0.0f;
        bool lockPositions = false;
    };
    std::vector<Action> actions;
    std::vector<bool> noneBlendMeshes;
    // The texture of each mesh by its name: the number the game uses for it.
    std::vector<std::pair<std::string, GLuint>> textures;
};

ModelState Capture(const BMD& model)
{
    ModelState state;
    state.lightEnable = model.LightEnable;
    state.specularStrength = model.SpecularStrength;
    state.contrastEnable = model.ContrastEnable;
    VectorCopy(model.BodyLight, state.bodyLight);
    state.boneHead = model.BoneHead;
    std::copy(std::begin(model.BoneFoot), std::end(model.BoneFoot), state.boneFoot.begin());
    state.bodyScale = model.BodyScale;
    VectorCopy(model.BodyOrigin, state.bodyOrigin);
    VectorCopy(model.BodyAngle, state.bodyAngle);
    state.bodyHeight = model.BodyHeight;
    state.streamMesh = model.StreamMesh;
    state.skin = model.Skin;
    state.hideSkin = model.HideSkin;
    state.velocity = model.Velocity;
    state.lightMap = model.bLightMap;
    state.offLight = model.bOffLight;
    state.billType = model.iBillType;
    state.sequenceId = model.m_iBMDSeqID;
    for (int i = 0; model.Actions != nullptr && i < model.NumActions; ++i)
    {
        state.actions.push_back({model.Actions[i].Loop, model.Actions[i].PlaySpeed, model.Actions[i].LockPositions});
    }
    for (int i = 0; model.Meshs != nullptr && i < model.NumMeshs; ++i)
    {
        state.noneBlendMeshes.push_back(model.Meshs[i].NoneBlendMesh);
        if (model.Textures != nullptr && model.IndexTexture != nullptr)
        {
            state.textures.emplace_back(model.Textures[i].FileName, model.IndexTexture[i]);
        }
    }
    return state;
}

// Whether a model's texture folder ("Item\\") may also look in its Texture folder: an item folder, in a
// Season 9 Realm.
bool IsItemTextureFallbackFolder(const std::wstring& folder)
{
    constexpr std::wstring_view ItemFolder = L"Item\\";
    return Data::SeasonData::ActiveSeason() == Data::SeasonData::Season::SeasonNine &&
           folder.size() >= ItemFolder.size() && _wcsnicmp(folder.c_str(), ItemFolder.data(), ItemFolder.size()) == 0;
}

// The folders below Data the model's textures were loaded from ("Item\\"), in the order of its meshes.
std::vector<std::wstring> TextureFolders(const ModelState& state)
{
    std::vector<std::wstring> folders;
    for (const auto& [name, index] : state.textures)
    {
        const BITMAP_t* bitmap = Bitmaps.FindTexture(index);
        if (bitmap == nullptr)
        {
            continue;
        }
        std::wstring path = Data::SeasonData::ToDataPath(bitmap->FileName);
        const auto slash = path.find_last_of(L"\\/");
        constexpr std::wstring_view DataPrefix = L"Data\\";
        if (slash == std::wstring::npos || path.size() <= DataPrefix.size() ||
            _wcsnicmp(path.c_str(), DataPrefix.data(), DataPrefix.size()) != 0)
        {
            continue;
        }
        std::wstring folder = path.substr(DataPrefix.size(), slash + 1 - DataPrefix.size());
        if (std::find(folders.begin(), folders.end(), folder) == folders.end())
        {
            folders.push_back(std::move(folder));
        }
    }
    return folders;
}

// `modelFolder` is the folder below Data the model file is in ("Item\\").
void Restore(BMD& model, const ModelState& state, const std::wstring& modelFolder)
{
    model.LightEnable = state.lightEnable;
    model.SpecularStrength = state.specularStrength;
    model.ContrastEnable = state.contrastEnable;
    VectorCopy(state.bodyLight, model.BodyLight);
    model.BoneHead = state.boneHead;
    std::copy(state.boneFoot.begin(), state.boneFoot.end(), std::begin(model.BoneFoot));
    model.BodyScale = state.bodyScale;
    VectorCopy(state.bodyOrigin, model.BodyOrigin);
    VectorCopy(state.bodyAngle, model.BodyAngle);
    model.BodyHeight = state.bodyHeight;
    model.StreamMesh = state.streamMesh;
    model.Skin = state.skin;
    model.HideSkin = state.hideSkin;
    model.Velocity = state.velocity;
    model.bLightMap = state.lightMap;
    model.bOffLight = state.offLight;
    model.iBillType = state.billType;
    model.m_iBMDSeqID = state.sequenceId;
    // The animations the game knows are the first ones, by number; the file's speeds apply to the others.
    const int actions = std::min<int>(model.NumActions, static_cast<int>(state.actions.size()));
    for (int i = 0; i < actions; ++i)
    {
        model.Actions[i].Loop = state.actions[static_cast<std::size_t>(i)].loop;
        model.Actions[i].PlaySpeed = state.actions[static_cast<std::size_t>(i)].playSpeed;
        model.Actions[i].LockPositions = state.actions[static_cast<std::size_t>(i)].lockPositions;
    }
    if (static_cast<std::size_t>(model.NumMeshs) == state.noneBlendMeshes.size())
    {
        for (int i = 0; i < model.NumMeshs; ++i)
        {
            model.Meshs[i].NoneBlendMesh = state.noneBlendMeshes[static_cast<std::size_t>(i)];
        }
    }

    // A texture the model had keeps its number (its bitmap is loaded again for the season by
    // ReloadSeasonTextures, also when the game gave the mesh a fixed one); a new name is looked for in the
    // folders the model's textures came from.
    std::vector<std::wstring> folders = TextureFolders(state);
    // The model's own folder last: a model whose meshes all had fixed textures names no folder.
    if (!modelFolder.empty() && std::find_if(folders.begin(), folders.end(), [&](const std::wstring& folder)
                                             { return _wcsicmp(folder.c_str(), modelFolder.c_str()) == 0; }) == folders.end())
    {
        folders.push_back(modelFolder);
    }
    for (int i = 0; i < model.NumMeshs; ++i)
    {
        const char* name = model.Textures[i].FileName;
        const auto known = std::find_if(state.textures.begin(), state.textures.end(), [&](const auto& texture)
                                        { return _stricmp(texture.first.c_str(), name) == 0; });
        if (known != state.textures.end())
        {
            model.IndexTexture[i] = known->second;
            continue;
        }
        GLuint index = BITMAP_UNKNOWN;
        const std::wstring file = Core::Text::FromUtf8(name);
        for (const std::wstring& folder : folders)
        {
            index = Bitmaps.LoadImage(L"Data\\" + folder + file, GL_NEAREST, GL_REPEAT);
            if (index != BITMAP_UNKNOWN)
            {
                break;
            }
        }
        // Season 9 keeps some item textures in the item folder's Texture folder (Data_S9\Item\Texture), which
        // no Season 6.3 model names: looked for there last, in a Season 9 Realm only.
        for (std::size_t f = 0; index == BITMAP_UNKNOWN && f < folders.size(); ++f)
        {
            if (IsItemTextureFallbackFolder(folders[f]))
            {
                index = Bitmaps.LoadImage(L"Data\\" + folders[f] + L"Texture\\" + file, GL_NEAREST, GL_REPEAT);
                if (index != BITMAP_UNKNOWN)
                {
                    mu::log::Get("data")->info("Season assets: texture {} of mesh {} found in {}Texture", name, i,
                                               Core::Text::ToUtf8(folders[f].c_str()));
                }
            }
        }
        if (index == BITMAP_UNKNOWN)
        {
            MU_LOG_WARN(mu::log::Get("data"), "Season assets: texture {} of mesh {} is in none of the model's folders; "
                        "the mesh keeps its texture", name, i);
        }
        if (index == BITMAP_UNKNOWN && i < static_cast<int>(state.textures.size()))
        {
            index = state.textures[static_cast<std::size_t>(i)].second;
        }
        model.IndexTexture[i] = index;
    }
}

// The number of animations each slot had as the startup loaded it (Season 6.3): the code plays them by number.
std::unordered_map<int, int>& StartupActions()
{
    static std::unordered_map<int, int> actions;
    return actions;
}

enum class ReopenResult
{
    NotLoaded,
    Reopened,
    Kept,
};

// Opens the model file of the slot again through the season data root.
ReopenResult Reopen(int slot, const std::wstring& file)
{
    BMD& model = Models[slot];
    if (!model.m_bCompletedAlloc)
    {
        return ReopenResult::NotLoaded;
    }
    const std::size_t nameStart = file.find_last_of(L"\\/") + 1;
    const std::wstring folder = file.substr(0, nameStart);
    const std::wstring name = file.substr(nameStart);
    // The first season change meets the model as the startup loaded it.
    const int startupActions = StartupActions().try_emplace(slot, model.NumActions).first->second;
    {
        // The code plays a model's animations by number: a file with fewer of them than the startup's would
        // stop some.
        const auto probe = std::make_unique<BMD>();
        if (!probe->Open2(folder.c_str(), name.c_str()) || probe->NumActions < startupActions)
        {
            MU_LOG_WARN(mu::log::Get("data"), "Season assets: model {} keeps {}: the other season's file {}", slot,
                        Core::Text::ToUtf8(file.c_str()),
                        probe->m_bCompletedAlloc ? "has fewer animations" : "does not open");
            return ReopenResult::Kept;
        }
    }
    const ModelState state = Capture(model);
    if (!model.Open2(folder.c_str(), name.c_str(), true))
    {
        return ReopenResult::Kept;
    }
    constexpr std::wstring_view DataPrefix = L"Data\\";
    const bool inData = folder.size() > DataPrefix.size() &&
                        _wcsnicmp(folder.c_str(), DataPrefix.data(), DataPrefix.size()) == 0;
    Restore(model, state, inData ? folder.substr(DataPrefix.size()) : std::wstring());
    return ReopenResult::Reopened;
}

void OpenSeasonNineItemModels(ReloadReport& report)
{
    const Data::Items::ModelLoader::SeasonNineModelsReport items = Data::Items::ModelLoader::OpenSeasonNineModels(
        {Render::Items::Styles::Exists, Render::Items::ItemEffects::Exists});
    report.seasonNineItems = items.opened;
}

enum class AsyncReloadPhase
{
    Idle,
    S9ItemsPre,
    SharedModels,
    S9ItemsPost,
    Textures,
    Sounds,
};

struct AsyncReloadState
{
    AsyncReloadPhase phase = AsyncReloadPhase::Idle;
    bool seasonNine = false;
    std::chrono::steady_clock::time_point startedAt{};
    int modelSlotCursor = MAX_WORLD_OBJECTS;
    Data::Items::ModelLoader::SeasonNineModelLoadState s9ItemJob;
    CGlobalBitmap::SeasonTextureReloadJob textureJob;
    ReloadReport report;
    double s9ItemsMs = 0.0;
    double sharedModelsMs = 0.0;
    double texturesMs = 0.0;
    double soundsMs = 0.0;
    double maxSliceMs = 0.0;
    int slices = 0;
};

AsyncReloadState& GetAsyncState()
{
    static AsyncReloadState state;
    return state;
}

bool StepAsyncStateImpl(AsyncReloadState& state, double budgetMs, ReloadReport* outReport)
{
    if (state.phase == AsyncReloadPhase::Idle)
    {
        if (outReport != nullptr)
        {
            *outReport = state.report;
        }
        return false;
    }

    const auto sliceStart = std::chrono::steady_clock::now();
    ++state.slices;
    const auto elapsedMs = [&sliceStart]()
    {
        return std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - sliceStart).count();
    };
    const auto remainingMs = [&elapsedMs, budgetMs]() { return std::max(0.1, budgetMs - elapsedMs()); };

    const Data::Items::ModelLoader::LookNames lookNames{Render::Items::Styles::Exists, Render::Items::ItemEffects::Exists};

    while (state.phase != AsyncReloadPhase::Idle)
    {
        switch (state.phase)
        {
        case AsyncReloadPhase::S9ItemsPre:
        {
            const auto t = std::chrono::steady_clock::now();
            Data::Items::ModelLoader::SeasonNineModelsReport s9Report;
            const bool more = Data::Items::ModelLoader::StepSeasonNineModels(state.s9ItemJob, lookNames, remainingMs(),
                                                                             &s9Report);
            state.s9ItemsMs += std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t).count();
            if (more)
            {
                state.maxSliceMs = std::max(state.maxSliceMs, elapsedMs());
                return true;
            }
            state.report.seasonNineItems = s9Report.opened;
            state.phase = AsyncReloadPhase::SharedModels;
            break;
        }
        case AsyncReloadPhase::SharedModels:
        {
            const auto t = std::chrono::steady_clock::now();
            while (Models != nullptr && state.modelSlotCursor < MAX_MODELS)
            {
                const int slot = state.modelSlotCursor++;
                if (!IsSharedModelSlot(slot))
                {
                    continue;
                }
                const std::wstring file = gLoadData.GetModelFile(slot);
                if (file.empty() || !Data::SeasonData::IsSharedPath(file) || !Data::SeasonData::HasSeasonCopy(file))
                {
                    continue;
                }
                switch (Reopen(slot, file))
                {
                case ReopenResult::Reopened:
                    ++state.report.models;
                    break;
                case ReopenResult::Kept:
                    ++state.report.modelsKept;
                    break;
                case ReopenResult::NotLoaded:
                    break;
                }
                if (elapsedMs() >= budgetMs && state.modelSlotCursor < MAX_MODELS)
                {
                    state.sharedModelsMs +=
                        std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t).count();
                    state.maxSliceMs = std::max(state.maxSliceMs, elapsedMs());
                    return true;
                }
            }
            state.sharedModelsMs +=
                std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t).count();
            if (state.seasonNine)
            {
                state.s9ItemJob = Data::Items::ModelLoader::PrepareSeasonNineModels();
                state.phase = AsyncReloadPhase::S9ItemsPost;
            }
            else
            {
                state.textureJob = Bitmaps.BeginReloadSeasonTextures();
                state.phase = AsyncReloadPhase::Textures;
            }
            break;
        }
        case AsyncReloadPhase::S9ItemsPost:
        {
            const auto t = std::chrono::steady_clock::now();
            Data::Items::ModelLoader::SeasonNineModelsReport s9Report;
            const bool more = Data::Items::ModelLoader::StepSeasonNineModels(state.s9ItemJob, lookNames, remainingMs(),
                                                                             &s9Report);
            state.s9ItemsMs += std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t).count();
            if (more)
            {
                state.maxSliceMs = std::max(state.maxSliceMs, elapsedMs());
                return true;
            }
            state.report.seasonNineItems = s9Report.opened;
            state.textureJob = Bitmaps.BeginReloadSeasonTextures();
            state.phase = AsyncReloadPhase::Textures;
            break;
        }
        case AsyncReloadPhase::Textures:
        {
            const auto t = std::chrono::steady_clock::now();
            const bool more = Bitmaps.StepReloadSeasonTextures(state.textureJob, remainingMs());
            state.texturesMs += std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t).count();
            if (more)
            {
                state.maxSliceMs = std::max(state.maxSliceMs, elapsedMs());
                return true;
            }
            state.report.textures = state.textureJob.reloaded;
            state.phase = AsyncReloadPhase::Sounds;
            break;
        }
        case AsyncReloadPhase::Sounds:
        {
            const auto t = std::chrono::steady_clock::now();
            state.report.sounds = ReloadSeasonSounds();
            // The track plays again from the active season's file when the map starts it.
            StopMp3(nullptr, TRUE);
            state.soundsMs += std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t).count();
            state.maxSliceMs = std::max(state.maxSliceMs, elapsedMs());

            state.report.seconds = std::chrono::duration<double>(std::chrono::steady_clock::now() - state.startedAt).count();
            state.report.workingSetAfter = WorkingSet();
            state.report.textureBytesAfter = Bitmaps.GetUsedTextureMemory();
            mu::log::Get("data")->info(
                "[AL-11] SeasonSharedAssets::Reload ({}): s9_items={:.1f} ms, shared_models={:.1f} ms, textures={:.1f} ms, sounds={:.1f} ms, total={:.1f} ms, slices={}, max_slice={:.1f} ms",
                state.seasonNine ? "Season 9" : "Season 6.3", state.s9ItemsMs, state.sharedModelsMs, state.texturesMs,
                state.soundsMs, state.report.seconds * 1000.0, state.slices, state.maxSliceMs);
            mu::log::Get("data")->info(
                "Season assets: {} models, {} textures and {} sounds loaded again for the {} season in {:.0f} ms ({} models "
                "kept, {} Season 9 items); working set {} -> {} MB, textures {} -> {} MB",
                state.report.models, state.report.textures, state.report.sounds,
                Data::SeasonData::ActiveSeason() == Data::SeasonData::Season::SeasonNine ? "Season 9" : "Season 6.3",
                state.report.seconds * 1000.0, state.report.modelsKept, state.report.seasonNineItems,
                state.report.workingSetBefore >> 20, state.report.workingSetAfter >> 20,
                state.report.textureBytesBefore >> 20, state.report.textureBytesAfter >> 20);
            state.phase = AsyncReloadPhase::Idle;
            if (outReport != nullptr)
            {
                *outReport = state.report;
            }
            return false;
        }
        case AsyncReloadPhase::Idle:
            break;
        }

        if (elapsedMs() >= budgetMs && state.phase != AsyncReloadPhase::Idle)
        {
            state.maxSliceMs = std::max(state.maxSliceMs, elapsedMs());
            return true;
        }
    }
    return false;
}

void InitAsyncState(AsyncReloadState& state)
{
    state = {};
    state.startedAt = std::chrono::steady_clock::now();
    state.report.workingSetBefore = WorkingSet();
    state.report.textureBytesBefore = Bitmaps.GetUsedTextureMemory();
    state.seasonNine = Data::SeasonData::ActiveSeason() == Data::SeasonData::Season::SeasonNine;
    if (!state.seasonNine)
    {
        state.s9ItemJob = Data::Items::ModelLoader::PrepareSeasonNineModels();
        state.phase = AsyncReloadPhase::S9ItemsPre;
    }
    else
    {
        state.phase = AsyncReloadPhase::SharedModels;
    }
}
} // namespace

bool IsSharedModelSlot(int slot)
{
    return slot >= MAX_WORLD_OBJECTS && slot < MAX_MODELS && !Data::Monsters::IsMonsterRangeSlot(slot) &&
           !Data::Monsters::IsNpcRangeSlot(slot);
}

void BeginAsyncReload()
{
    InitAsyncState(GetAsyncState());
}

bool StepAsyncReload(double budgetMs, ReloadReport* outReport)
{
    return StepAsyncStateImpl(GetAsyncState(), budgetMs, outReport);
}

bool IsAsyncReloadActive()
{
    return GetAsyncState().phase != AsyncReloadPhase::Idle;
}

ReloadReport Reload()
{
    AsyncReloadState local;
    InitAsyncState(local);
    ReloadReport report;
    while (StepAsyncStateImpl(local, 1e9, &report))
    {
    }
    return report;
}
} // namespace World::SeasonSharedAssets
