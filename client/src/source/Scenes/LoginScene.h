#pragma once

// LoginScene.h - Login scene management

#include "Core/Platform/WinCompat.h"
#include "Render/Textures/ZzzOpenglUtil.h"  // For vec3_t

// Login scene lifecycle
void CreateLogInScene();
void NewMoveLogInScene();
bool NewRenderLogInScene(HDC hDC);
// Incremental realm switch reload for the login scene (called between frames in PrepareSceneBeforeFrame).
void StepLoginSceneRealmReload(double budgetMs = 12.0);
bool IsLoginSceneRealmReloadPending();
void RecordRealmSwitchFrameMs(double frameMs);
void BeginRealmSwitchTelemetry(const char* targetLabel);
void EndRealmSwitchTelemetry(bool cancelled = false);

// The login screen's music, asked for every frame: the credits' theme while they are open, the login theme
// otherwise and on the frame a login goes through, so the character select keeps the login theme.
void PlayLogInSceneMusic();

// Camera animation
void MoveCamera();
void MoveCharacterCamera(vec3_t Origin, vec3_t Position, vec3_t Angle);

// LoginScene camera accessors (for external use)
int GetLoginCameraCount();
int GetLoginCameraWalkCut();

// State variables (extern - defined in ZzzScene.cpp)
extern int DeleteGuildIndex;
