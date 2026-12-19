#include "stdafx.h"

#include "Scenes/SeasonNineSceneState.h"

#include "Core/Platform/PathResolve.h"
#include "Core/Text/Utf8Path.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Data/GameConfig/GameConfig.h"
#include "Data/GameConfig/GameConfigConstants.h"
#include "Data/SeasonData/SeasonDataRoot.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "World/MapInfra/MapManager.h"

#include <array>
#include <cctype>
#include <cstdint>
#include <cstdlib>
#include <fstream>
#include <iterator>
#include <optional>
#include <string>
#include <vector>

float RequestTerrainHeight(float xf, float yf);

namespace Scenes::SeasonNineScene
{
namespace
{
using GameLogic::SeasonNine::RealmKey;
using GameLogic::SeasonNine::RealmSessionCache;
namespace S9 = World::SeasonNineScenes;

bool s_loginLoaded = false;
bool s_loginSeasonNine = false;
bool s_characterSeasonNine = false;

std::optional<S9::ScenePose> ReadPose(int folder)
{
    const std::string path = "Data_S9/World" + std::to_string(folder) + "/Camera_Angle_Position.bmd";
    std::vector<std::uint8_t> bytes;
    if (!Data::SeasonData::ReadPakOrDiskBytes(Core::Text::PathFromUtf8(path).wstring(), bytes))
        return std::nullopt;
    return S9::ReadCameraFile(bytes);
}

const S9::ScenePose& PoseOf(int folder, S9::ScenePose (*fallback)())
{
    static std::array<std::optional<S9::ScenePose>, 2> poses;
    auto& pose = poses[folder == S9::LoginSceneFolder ? 0 : 1];
    if (!pose)
    {
        pose = ReadPose(folder);
        if (!pose)
        {
            mu::log::Get("data")->warn("Season 9 scene {}: Camera_Angle_Position.bmd not read, built-in camera", folder);
            pose = fallback();
        }
    }
    return *pose;
}

std::string LastRealm()
{
    if (const char* envRealm = std::getenv(CfgFiles::CfgEnvHnmoRealm); envRealm != nullptr && envRealm[0] != '\0')
    {
        std::string trimmed(envRealm);
        const auto first = trimmed.find_first_not_of(" \t\r\n");
        if (first != std::string::npos)
        {
            const auto last = trimmed.find_last_not_of(" \t\r\n");
            trimmed = trimmed.substr(first, last - first + 1);
            for (char& ch : trimmed)
            {
                ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
            }
            return trimmed;
        }
    }
    const std::wstring realm = GameConfig::GetInstance().GetLastRealm();
    return std::string(realm.begin(), realm.end());
}

bool RealmIsSeasonNine()
{
    return RealmSessionCache::Instance().ActiveRealm() == RealmKey::SeasonNine;
}

bool LoginWantsSeasonNine()
{
    const bool realmKnown = RealmSessionCache::Instance().Discovery().ok;
    return S9::ChooseScene(realmKnown, RealmIsSeasonNine(), LastRealm()) == S9::SceneSeason::SeasonNine;
}
} // namespace

bool WantsSeasonNine(int world)
{
    if (world == WD_73NEW_LOGIN_SCENE)
        return LoginWantsSeasonNine();
    if (world == WD_74NEW_CHARACTER_SCENE)
        return RealmIsSeasonNine();
    return false;
}

void SetLoaded(int world, bool seasonNine)
{
    if (world == WD_73NEW_LOGIN_SCENE)
    {
        s_loginLoaded = true;
        s_loginSeasonNine = seasonNine;
    }
    else if (world == WD_74NEW_CHARACTER_SCENE)
    {
        s_characterSeasonNine = seasonNine;
    }
}

bool IsLoginSceneSeasonNine()
{
    return s_loginSeasonNine && gMapManager.WorldActive == WD_73NEW_LOGIN_SCENE;
}

bool IsCharacterSceneSeasonNine()
{
    return s_characterSeasonNine && gMapManager.WorldActive == WD_74NEW_CHARACTER_SCENE;
}

const S9::ScenePose& LoginPose()
{
    return PoseOf(S9::LoginSceneFolder, &S9::DefaultLoginScenePose);
}

const S9::ScenePose& CharacterPose()
{
    return PoseOf(S9::CharacterSceneFolder, &S9::DefaultCharacterScenePose);
}

void CharacterPlace(int slot, float& x, float& y, float& angle)
{
    if (WantsSeasonNine(WD_74NEW_CHARACTER_SCENE))
    {
        const S9::CharacterPlace place = S9::PlaceOfSlot(CharacterPose(), slot);
        x = place.x;
        y = place.y;
        angle = place.angle;
        return;
    }
    // Season 6.3's five places (world 74's files, World75).
    static constexpr float Places[5][3] = {
        {8008.0f, 18885.0f, 115.0f}, {7986.0f, 19145.0f, 90.0f}, {8046.0f, 19400.0f, 75.0f},
        {8133.0f, 19645.0f, 60.0f},  {8282.0f, 19845.0f, 35.0f},
    };
    const int index = slot < 0 ? 0 : (slot > 4 ? 4 : slot);
    x = Places[index][0];
    y = Places[index][1];
    angle = Places[index][2];
}

float CharacterHeight(int slot)
{
    if (!IsCharacterSceneSeasonNine())
        return 163.0f;
    float x = 0.f, y = 0.f, angle = 0.f;
    CharacterPlace(slot, x, y, angle);
    return RequestTerrainHeight(x, y);
}

void RealmChosen()
{
    const RealmKey realm = RealmSessionCache::Instance().ActiveRealm();
    const wchar_t* name = realm == RealmKey::SeasonNine ? L"s9" : (realm == RealmKey::Arena ? L"arena" : L"s6");
    GameConfig::GetInstance().SetLastRealm(name);
}

bool LoginSceneNeedsReload()
{
    return s_loginLoaded && gMapManager.WorldActive == WD_73NEW_LOGIN_SCENE &&
           LoginWantsSeasonNine() != s_loginSeasonNine;
}
} // namespace Scenes::SeasonNineScene
