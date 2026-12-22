#include "World/MapInfra/SeasonNineScenes.h"

#include "Render/Terrain/ModulusTerrainFile.h"

#include <cmath>
#include <cstdlib>
#include <string>

namespace World::SeasonNineScenes
{
namespace
{
constexpr float Pi = 3.14159265358979323846f;

std::string_view Trim(std::string_view text)
{
    while (!text.empty() && (text.front() == ' ' || text.front() == '\t' || text.front() == '\r'))
        text.remove_prefix(1);
    while (!text.empty() && (text.back() == ' ' || text.back() == '\t' || text.back() == '\r' || text.back() == '\0'))
        text.remove_suffix(1);
    return text;
}

std::optional<float> ToFloat(std::string_view text)
{
    const std::string value(Trim(text));
    if (value.empty())
        return std::nullopt;
    char* end = nullptr;
    const float number = std::strtof(value.c_str(), &end);
    if (end == value.c_str())
        return std::nullopt;
    return number;
}

int AxisIndex(std::string_view key)
{
    if (key == "Angle X" || key == "Position X")
        return 0;
    if (key == "Angle Y" || key == "Position Y")
        return 1;
    if (key == "Angle Z" || key == "Position Z")
        return 2;
    return -1;
}
} // namespace

ScenePose DefaultLoginScenePose()
{
    ScenePose pose;
    pose.cameraAngle = {-84.5f, 0.f, -45.f};
    pose.heroPosition = {21979.001953f, 10078.375f, 178.539886f};
    pose.cameraPosition = {24475.796875f, 7581.581055f, 1834.539917f};
    pose.fov = 35.f;
    return pose;
}

ScenePose DefaultCharacterScenePose()
{
    ScenePose pose;
    pose.cameraAngle = {-84.5f, 0.f, -80.f};
    pose.heroPosition = {14229.295898f, 12360.358398f, 169.5f};
    pose.cameraPosition = {15215.088867f, 12186.536133f, 495.500061f};
    pose.fov = 35.f;
    return pose;
}

std::optional<ScenePose> ParseCameraFile(std::string_view text)
{
    ScenePose pose;
    std::array<bool, 3> angle{}, camera{}, hero{};
    bool fov = false;
    std::string_view section;
    while (!text.empty())
    {
        const auto newline = text.find('\n');
        std::string_view line = Trim(text.substr(0, newline));
        text = newline == std::string_view::npos ? std::string_view{} : text.substr(newline + 1);
        if (line.empty())
            continue;
        if (line.front() == '[')
        {
            section = line;
            continue;
        }
        const auto equals = line.find('=');
        if (equals == std::string_view::npos)
            continue;
        const std::string_view key = Trim(line.substr(0, equals));
        const std::optional<float> value = ToFloat(line.substr(equals + 1));
        if (!value)
            continue;
        const int axis = AxisIndex(key);
        if (section == "[CAMERA ANGLE]" && axis >= 0)
        {
            pose.cameraAngle[axis] = *value;
            angle[axis] = true;
        }
        else if (section == "[HERO POSITION]" && axis >= 0)
        {
            pose.heroPosition[axis] = *value;
            hero[axis] = true;
        }
        else if (section == "[CAMERA POSITION]" && axis >= 0)
        {
            pose.cameraPosition[axis] = *value;
            camera[axis] = true;
        }
        else if (section == "[CAMERA FOV]" && key == "FOV" && *value > 1.f && *value < 179.f)
        {
            pose.fov = *value;
            fov = true;
        }
    }
    for (int i = 0; i < 3; ++i)
    {
        if (!angle[i] || !camera[i] || !hero[i])
            return std::nullopt;
    }
    if (!fov)
        pose.fov = 35.f;
    return pose;
}

std::optional<ScenePose> ReadCameraFile(std::span<const std::uint8_t> file)
{
    const auto body = Render::Terrain::ModulusTerrainFile::Decode(file, Render::Terrain::ModulusTerrainFile::MapMagic);
    if (!body || body->empty())
        return std::nullopt;
    return ParseCameraFile(std::string_view(reinterpret_cast<const char*>(body->data()), body->size()));
}

CharacterPlace PlaceOfSlot(const ScenePose& scene, int slot)
{
    // The five pedestals of the scene (EncTerrain94.obj, object types 13 to 17, each with its markers, types
    // 60 and 61, on it), from the left of the view to the right.
    constexpr std::array<std::array<float, 2>, 5> Pedestals = {{
        {13379.f, 11958.f},
        {13367.f, 12229.f},
        {13384.f, 12503.f},
        {13468.f, 12764.f},
        {13566.f, 13018.f},
    }};
    const int index = slot < 0 ? 0 : (slot > 4 ? 4 : slot);

    CharacterPlace place;
    place.x = Pedestals[index][0];
    place.y = Pedestals[index][1];
    // Each faces the camera. The game's Angle[2] = a faces (sin a, -cos a): the Season 6.3 middle place, at
    // 75, faces its camera at yaw -75.
    const float dx = scene.cameraPosition[0] - place.x;
    const float dy = scene.cameraPosition[1] - place.y;
    place.angle = std::atan2(dx, -dy) * 180.f / Pi;
    return place;
}

std::string ExpectedRealm(bool enteredRealm, std::string_view launcherRealm, std::string_view savedRealm)
{
    const auto first = launcherRealm.find_first_not_of(" \t\r\n");
    if (enteredRealm || first == std::string_view::npos)
    {
        return std::string(savedRealm);
    }
    std::string realm(launcherRealm.substr(first, launcherRealm.find_last_not_of(" \t\r\n") - first + 1));
    for (char& ch : realm)
    {
        ch = ch >= 'A' && ch <= 'Z' ? static_cast<char>(ch - 'A' + 'a') : ch;
    }
    return realm;
}

SceneSeason ChooseScene(bool realmKnown, bool realmIsSeasonNine, std::string_view lastRealm)
{
    if (realmKnown)
        return realmIsSeasonNine ? SceneSeason::SeasonNine : SceneSeason::SeasonSix;
    return lastRealm == LastRealmSeasonNine ? SceneSeason::SeasonNine : SceneSeason::SeasonSix;
}
} // namespace World::SeasonNineScenes
