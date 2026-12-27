#pragma once

#include <array>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <vector>
#include <cstdint>

// The login and character select scenes of a Season 9 Realm. Season 6.3 draws them on worlds 73 and 74 (files
// World74/Object74 and World75/Object75); Season 9 has its own two scenes in Data_S9: World95/Object95 is the
// login scene (the harbour with the sailing ships) and World94/Object94 the character select scene (the garden).
// No server map loads them. The client keeps its two scene worlds (WD_73NEW_LOGIN_SCENE, WD_74NEW_CHARACTER_SCENE)
// and only reads their files from the Season 9 folders while the scene is Season 9's.
//
// Each Season 9 scene folder has a Camera_Angle_Position.bmd: a ModulusCipher file ("MAP\x01") whose body is a
// short ini text: [CAMERA ANGLE] Angle X/Y/Z, [HERO POSITION] Position X/Y/Z, [CAMERA POSITION] Position X/Y/Z,
// [CAMERA DISTANCE], [CAMERA RATIO] Ratio=1.777778 and [CAMERA FOV] FOV=35. The camera stands still in both
// scenes (Season 9 has no camera walk script, CWScript<n>.cws, for them).
namespace World::SeasonNineScenes
{
// The data folders (World<n>, Object<n>) of the Season 9 scenes.
inline constexpr int LoginSceneFolder = 95;
inline constexpr int CharacterSceneFolder = 94;

// The camera of a scene as its Camera_Angle_Position.bmd sets it. `angle` is the game's camera angle
// (Angle[0] pitch, Angle[2] yaw); `fov` the vertical field of view in degrees.
struct ScenePose
{
    std::array<float, 3> cameraPosition{};
    std::array<float, 3> cameraAngle{};
    std::array<float, 3> heroPosition{};
    float fov = 35.f;
};

// The values of the files in the repository's Data_S9 (World94 and World95), for when the file cannot be read.
[[nodiscard]] ScenePose DefaultLoginScenePose();
[[nodiscard]] ScenePose DefaultCharacterScenePose();

// Reads the text of a decrypted Camera_Angle_Position.bmd; nothing when a camera value is missing.
[[nodiscard]] std::optional<ScenePose> ParseCameraFile(std::string_view text);
// Decrypts and reads a whole Camera_Angle_Position.bmd as it is on disk.
[[nodiscard]] std::optional<ScenePose> ReadCameraFile(std::span<const std::uint8_t> file);

// Where a character of the account stands in the Season 9 character select scene and which way it faces
// (the game's Angle[2], degrees): the scene's five pedestals (objects 13 to 17 of EncTerrain94.obj), slot 0 on
// the left of the view. The angles and the heights are fixed values of the scene, not taken from the camera or the
// ground: a rider of a Dinorant stands higher, because that mount's feet hang below its own origin.
struct CharacterPlace
{
    float x = 0.f;
    float y = 0.f;
    float angle = 0.f;
};
inline constexpr std::array<float, 5> FixedCharacterYaws = {115.f, 90.f, 75.f, 60.f, 35.f};
inline constexpr float CharacterBaseHeight = 169.5f;
inline constexpr float CharacterDinorantHeight = 194.5f;

[[nodiscard]] CharacterPlace PlaceOfSlot(int slot);
// Whether the worn helper item (group * 512 + number) is a Horn of Dinorant (group 13, number 3).
[[nodiscard]] constexpr bool RidesDinorant(int helperItemType) noexcept
{
    return helperItemType == 13 * 512 + 3;
}
[[nodiscard]] constexpr float HeightOfSlot(bool dinorant = false) noexcept
{
    return dinorant ? CharacterDinorantHeight : CharacterBaseHeight;
}

// True for an object of a scene folder (LoginSceneFolder, CharacterSceneFolder) that only marks a place or where an
// effect plays: a bare box, never drawn. The character scene's are the characters' five places (13 to 17), the
// shooting stars (39, 40) and the smoke (54 to 56), the login scene's the fog (38) and the smoke (54). The same
// list as the web game's (web/src/world.ts, HIDDEN_OBJECTS).
[[nodiscard]] bool IsMarkerObject(int folder, int type);

// Which scene the login screen shows. The Realm is known only once the server list's discovery answered (the
// Season 9 connect port in config.ini, or a realm tab); before that the login screen shows the scene of the last
// Realm the player entered (config.ini [CONNECTION SETTINGS] LastRealm), and it changes to the Realm's own scene
// as soon as the Realm is known.
enum class SceneSeason
{
    SeasonSix,
    SeasonNine,
};
// The Realm to expect until it is known: the launcher's choice (HNMO_REALM), or the saved one when the launcher gave
// none or the player already entered a Realm in this run (`enteredRealm`; the saved one is that Realm then).
[[nodiscard]] std::string ExpectedRealm(bool enteredRealm, std::string_view launcherRealm, std::string_view savedRealm);
[[nodiscard]] SceneSeason ChooseScene(bool realmKnown, bool realmIsSeasonNine, std::string_view lastRealm);

// The Realm names config.ini keeps ("s6", "s9", "arena", "classic").
inline constexpr std::string_view LastRealmSeasonNine = "s9";
} // namespace World::SeasonNineScenes
