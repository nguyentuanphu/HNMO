#pragma once

#include <cstdint>

// What the client does when the connection to the server is lost, and what the player is told. Decisions only
// (tests/network/test_connection_loss.cpp); ReconnectManager and LoginSceneReconnect carry them out.

// Where the player was when the connection closed.
enum class LostIn
{
    LoginScreen,
    Characters,
    Loading,
    World,
};

enum class AfterLoss
{
    LoginScreenHandles, // nothing is lost before the login: LoginSceneReconnect connects again when needed
    Reconnect,          // the reconnect dialog, back to the same character
    ReturnToLogin,      // the login screen with a notice: this session can't be resumed by itself
    Wait,               // the world still loads: decided once it is there
};

inline AfterLoss AfterConnectionLoss(LostIn where, bool canResume)
{
    switch (where)
    {
    case LostIn::LoginScreen:
        return AfterLoss::LoginScreenHandles;
    case LostIn::Loading:
        return AfterLoss::Wait;
    case LostIn::World:
        return canResume ? AfterLoss::Reconnect : AfterLoss::ReturnToLogin;
    case LostIn::Characters:
        break;
    }
    return AfterLoss::ReturnToLogin;
}

// Why the player is back on the login screen.
enum class LossNotice
{
    Disconnected, // the connection was lost, or the reconnect gave up
    SignInAgain,  // the client has no password to come back with (a login by the website's one-time ticket)
    Kicked,       // the host ended the session
};

// The notice after a loss without a reconnect.
inline LossNotice NoticeAfterLoss(LostIn where, bool kicked)
{
    if (kicked)
    {
        return LossNotice::Kicked;
    }
    return where == LostIn::World ? LossNotice::SignInAgain : LossNotice::Disconnected;
}

// How many logins a reconnect sends into refusals that pass by themselves. A try takes about 15 seconds, so they
// last longer than the server keeps a lost session (two minutes by default).
constexpr int MaxPassingRefusals = 12;

// A login answer that may be another one a moment later: the old session is still on the server, the server is full
// or busy. The others (wrong password, blocked, a new version needed ...) stay as they are.
inline bool IsPassingLoginRefusal(std::uint8_t result)
{
    constexpr std::uint8_t AlreadyConnected = 0x03;
    constexpr std::uint8_t ServerFull = 0x04;
    constexpr std::uint8_t ServerBusy = 0x07;
    return result == AlreadyConnected || result == ServerFull || result == ServerBusy;
}

// Whether the reconnect logs in again after its `refusals`-th refused login; otherwise it ends and the player reads why.
inline bool TriesAgainAfterRefusal(std::uint8_t result, int refusals)
{
    return IsPassingLoginRefusal(result) && refusals < MaxPassingRefusals;
}
