#pragma once

#include <string_view>

// Login and character-select screen changes the server reports. Strings are borrowed for the call.
namespace UI::LoginScene
{
// Shows the server picker once the list has arrived, unless the credits are playing.
void ServerListReceived();
void ShowLoginWindow();
void HideLoginWindow();

// True while the screen waits for a server's answer and shows nothing to click: after a
// server was picked, after the login was sent, before the first server list.
bool IsWaitingForServer();
bool IsServerListShown();
// The login screen's windows were built and are the current ones.
bool IsLoginScreenUp();

// `messageCode` is one of the scene's popup message ids (MESSAGE_* or RECEIVE_*_FAIL*).
// `text` replaces the message's own words (MESSAGE_SERVER_LOST_RECONNECT).
void ShowMessage(int messageCode);
void ShowMessage(int messageCode, std::wstring_view text);
void CloseMessage();
// True while the popup shows this message.
bool IsShowingMessage(int messageCode);
void AddServerMessage(std::wstring_view text);

// Refreshes the character list after a character was created.
void CharacterCreated();
}
