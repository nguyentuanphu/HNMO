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
    // The Season 6.3 places (WSclient.cpp) lie across the view about 250 units apart at 1,770 units from the
    // camera, the outer two about 100 units nearer, each facing the camera and the outer ones turned in by
    // 40 and 15 degrees. The same shape here, scaled to this scene's 1,000 units from camera to hero.
    constexpr std::array<float, 5> Across = {-330.f, -165.f, 0.f, 165.f, 330.f};
    constexpr std::array<float, 5> Nearer = {60.f, 15.f, 0.f, 15.f, 60.f};
    constexpr std::array<float, 5> TurnIn = {40.f, 15.f, 0.f, -15.f, -40.f};
    const int index = slot < 0 ? 0 : (slot > 4 ? 4 : slot);

    // The horizontal part of the camera's forward (DefaultCamera::UpdateFrustum: (-sin A0 sin A2, -sin A0 cos A2)).
    const float pitch = scene.cameraAngle[0] * Pi / 180.f;
    const float yaw = scene.cameraAngle[2] * Pi / 180.f;
    const float forwardX = -std::sin(pitch) * std::sin(yaw);
    const float forwardY = -std::sin(pitch) * std::cos(yaw);
    const float length = std::hypot(forwardX, forwardY);
    const float fx = length > 0.f ? forwardX / length : 0.f;
    const float fy = length > 0.f ? forwardY / length : 1.f;
    // Across the view, slot 0 to slot 4 in the order of the Season 6.3 places on the screen.
    const float rx = fy;
    const float ry = -fx;

    CharacterPlace place;
    place.x = scene.heroPosition[0] + rx * Across[index] - fx * Nearer[index];
    place.y = scene.heroPosition[1] + ry * Across[index] - fy * Nearer[index];
    // Facing the camera is Angle[2] = -yaw (the Season 6.3 middle place faces its camera at -75 with 75).
    place.angle = -scene.cameraAngle[2] + TurnIn[index];
    return place;
}

SceneSeason ChooseScene(bool realmKnown, bool realmIsSeasonNine, std::string_view lastRealm)
{
    if (realmKnown)
        return realmIsSeasonNine ? SceneSeason::SeasonNine : SceneSeason::SeasonSix;
    return lastRealm == LastRealmSeasonNine ? SceneSeason::SeasonNine : SceneSeason::SeasonSix;
}
} // namespace World::SeasonNineScenes
