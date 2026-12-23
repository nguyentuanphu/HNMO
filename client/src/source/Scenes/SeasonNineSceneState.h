#pragma once

#include "World/MapInfra/SeasonNineScenes.h"

// Which season's login and character select scene the client shows, and the Season 9 scenes' camera and places
// (World/MapInfra/SeasonNineScenes.h). A Season 9 Realm shows Season 9's scenes (Data_S9 World95/World94), a
// Season 6.3 or Arena Realm Season 6.3's. Before the Realm is known (the server list's discovery has not answered
// yet) the login screen shows the scene of the last Realm the player entered; when the Realm becomes known and
// it is another one, the login scene is loaded again with the Realm's scene.
namespace Scenes::SeasonNineScene
{
// True when the scene world `world` (WD_73NEW_LOGIN_SCENE or WD_74NEW_CHARACTER_SCENE) is to be loaded from
// Season 9's files now. False for any other world.
[[nodiscard]] bool WantsSeasonNine(int world);

// Set by CMapManager::LoadWorld: the scene world now loaded and whether it is Season 9's.
void SetLoaded(int world, bool seasonNine);
// True while the loaded login or character select world is Season 9's (and that world is active).
[[nodiscard]] bool IsLoginSceneSeasonNine();
[[nodiscard]] bool IsCharacterSceneSeasonNine();

// The camera of the loaded Season 9 scene (its Camera_Angle_Position.bmd, read once).
[[nodiscard]] const World::SeasonNineScenes::ScenePose& LoginPose();
[[nodiscard]] const World::SeasonNineScenes::ScenePose& CharacterPose();

// Where a character of the list stands and faces in the character select scene of the active Realm (Season 6.3's
// five places, or Season 9's), and its standing height there (`darkHorse` raises Season 9 from 169.5 to 194.5).
void CharacterPlace(int slot, float& x, float& y, float& angle);
[[nodiscard]] float CharacterHeight(int slot, bool darkHorse = false);

// The Realm is known (server list discovery, or a realm tab): remembered as the last Realm in config.ini.
void RealmChosen();

// True when the login scene on screen is not the scene the Realm now wants (checked by the login scene, which
// loads its world again between frames).
[[nodiscard]] bool LoginSceneNeedsReload();
} // namespace Scenes::SeasonNineScene
