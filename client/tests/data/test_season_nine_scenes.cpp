#include <cmath>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <vector>

#include <doctest.h>

#include "World/MapInfra/SeasonNineScenes.h"

namespace
{
namespace Scenes = World::SeasonNineScenes;

std::vector<std::uint8_t> ReadBytes(const std::filesystem::path& path)
{
    std::ifstream input(path, std::ios::binary);
    return {std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};
}

std::filesystem::path SceneFile(int folder)
{
    return std::filesystem::path(MU_TEST_S9_DATA_DIR) / ("World" + std::to_string(folder)) /
           "Camera_Angle_Position.bmd";
}

void CheckSame(const Scenes::ScenePose& a, const Scenes::ScenePose& b)
{
    for (int i = 0; i < 3; ++i)
    {
        CHECK(a.cameraPosition[i] == doctest::Approx(b.cameraPosition[i]));
        CHECK(a.cameraAngle[i] == doctest::Approx(b.cameraAngle[i]));
        CHECK(a.heroPosition[i] == doctest::Approx(b.heroPosition[i]));
    }
    CHECK(a.fov == doctest::Approx(b.fov));
}
} // namespace

TEST_CASE("Season 9 scenes: the camera files of the login (95) and character select (94) scenes")
{
    // The built-in camera is the files' own values, so a client without the files still shows the scene alike.
    const auto login = Scenes::ReadCameraFile(ReadBytes(SceneFile(Scenes::LoginSceneFolder)));
    REQUIRE(login.has_value());
    CheckSame(*login, Scenes::DefaultLoginScenePose());
    CHECK(login->cameraAngle[2] == doctest::Approx(-45.f));
    CHECK(login->fov == doctest::Approx(35.f));

    const auto character = Scenes::ReadCameraFile(ReadBytes(SceneFile(Scenes::CharacterSceneFolder)));
    REQUIRE(character.has_value());
    CheckSame(*character, Scenes::DefaultCharacterScenePose());
    CHECK(character->cameraAngle[0] == doctest::Approx(-84.5f));
    CHECK(character->cameraAngle[2] == doctest::Approx(-80.f));
}

TEST_CASE("Season 9 scenes: the camera text needs every camera value")
{
    const char* text = "[CAMERA ANGLE]\r\nAngle X=-84.5\r\nAngle Y=0\r\nAngle Z=-80\r\n[HERO POSITION]\r\nPosition X=1\r\n"
                       "Position Y=2\r\nPosition Z=3\r\n[CAMERA POSITION]\r\nPosition X=4\r\nPosition Y=5\r\n"
                       "Position Z=6\r\nPosition[2]=-525\r\n[CAMERA FOV]\r\nFOV=40\r\n";
    const auto pose = Scenes::ParseCameraFile(text);
    REQUIRE(pose.has_value());
    CHECK(pose->heroPosition[2] == doctest::Approx(3.f));
    CHECK(pose->cameraPosition[0] == doctest::Approx(4.f));
    CHECK(pose->cameraPosition[2] == doctest::Approx(6.f));
    CHECK(pose->fov == doctest::Approx(40.f));

    CHECK_FALSE(Scenes::ParseCameraFile("[CAMERA ANGLE]\nAngle X=1\nAngle Y=2\nAngle Z=3\n").has_value());
    CHECK_FALSE(Scenes::ReadCameraFile(std::vector<std::uint8_t>{'M', 'A', 'P'}).has_value());
}

TEST_CASE("Season 9 scenes: the five character places are the scene's pedestals, facing the camera")
{
    const Scenes::ScenePose scene = Scenes::DefaultCharacterScenePose();
    const float dx = scene.heroPosition[0] - scene.cameraPosition[0];
    const float dy = scene.heroPosition[1] - scene.cameraPosition[1];
    const float distance = std::hypot(dx, dy);
    const float fx = dx / distance, fy = dy / distance;

    // The middle pedestal (object type 15 of EncTerrain94.obj), facing the camera like the scene's yaw.
    const auto middle = Scenes::PlaceOfSlot(scene, 2);
    CHECK(middle.x == doctest::Approx(13384.f));
    CHECK(middle.y == doctest::Approx(12503.f));
    CHECK(middle.angle == doctest::Approx(80.f).epsilon(0.02));

    float lastAcross = -1e9f;
    for (int slot = 0; slot < 5; ++slot)
    {
        const auto place = Scenes::PlaceOfSlot(scene, slot);
        const float px = place.x - scene.cameraPosition[0], py = place.y - scene.cameraPosition[1];
        const float across = px * fy - py * fx;
        const float along = px * fx + py * fy;
        // In the order of the slots across the view, inside the 4:3 view's width, at least 200 units apart.
        CHECK(across > lastAcross + 200.f);
        lastAcross = across;
        CHECK(std::abs(across) < along * std::tan(17.5f * 3.14159265f / 180.f) * 4.f / 3.f);
        // Facing the camera: Angle[2] = a faces (sin a, -cos a).
        const float a = place.angle * 3.14159265f / 180.f;
        const float toCamera = std::hypot(px, py);
        CHECK(std::sin(a) * -px / toCamera + -std::cos(a) * -py / toCamera == doctest::Approx(1.f).epsilon(0.001));
    }
    CHECK(Scenes::PlaceOfSlot(scene, -1).x == doctest::Approx(Scenes::PlaceOfSlot(scene, 0).x));
    CHECK(Scenes::PlaceOfSlot(scene, 9).y == doctest::Approx(Scenes::PlaceOfSlot(scene, 4).y));
}

TEST_CASE("Season 9 scenes: the login screen's scene before and after the Realm is known")
{
    using Scenes::SceneSeason;
    CHECK(Scenes::ChooseScene(false, false, "") == SceneSeason::SeasonSix);
    CHECK(Scenes::ChooseScene(false, false, "s6") == SceneSeason::SeasonSix);
    CHECK(Scenes::ChooseScene(false, false, "s9") == SceneSeason::SeasonNine);
    CHECK(Scenes::ChooseScene(true, false, "s9") == SceneSeason::SeasonSix);
    CHECK(Scenes::ChooseScene(true, true, "s6") == SceneSeason::SeasonNine);
    CHECK(Scenes::ChooseScene(false, false, "arena") == SceneSeason::SeasonSix);
    CHECK(Scenes::ChooseScene(false, false, "classic") == SceneSeason::SeasonSix);

    // The launcher's Realm counts until one was entered; after that the login screen shows that one's scene.
    CHECK(Scenes::ExpectedRealm(false, " S9 ", "s6") == "s9");
    CHECK(Scenes::ExpectedRealm(false, "classic", "s9") == "classic");
    CHECK(Scenes::ExpectedRealm(false, "", "s9") == "s9");
    CHECK(Scenes::ExpectedRealm(false, "  ", "arena") == "arena");
    CHECK(Scenes::ExpectedRealm(true, "s9", "classic") == "classic");
}
