#pragma once

#include <cstdint>
#include <memory>

#include "Core/Globals/_define.h"  // MAX_USERNAME_SIZE, MAX_PASSWORD_SIZE

#include "Network/Reconnect/StandbyCheck.h"
#include "Network/Server/ConnectionKind.h"

class Connection;

// Drives automatic reconnection after an in-game disconnect (issue #338).
//
// When the connection to the game server drops while playing, the client caches
// the data needed to resume the session (game-server address, account
// credentials, selected character) and replays the normal
// connect -> login -> character-list -> select-character -> join sequence,
// trying to connect every few seconds until the server is back. Because the
// server persists character state, re-entering the game restores the player
// exactly where they left off.
//
// The manager only injects the two steps the scene loops cannot do on their own
// (sending the login and picking the character). Everything else flows through
// the existing per-frame scene state machine (NewMoveLogInScene /
// NewMoveCharacterScene / StartGame), which advances on CurrentProtocolState.
class ReconnectManager
{
public:
    enum class Phase
    {
        Idle,          // not reconnecting
        Probing,       // in-game, world still rendered; connecting in the background until the server answers
        Connecting,    // socket opened, waiting for the server hello
        LoggingIn,     // login sent, login/character scene loops are driving
        SelectingChar, // character list arrived, selecting the cached character
        Joining,       // loading into the world
        Retrying,      // post-teardown: re-connect + re-login attempt failed, retry
        Done,          // back in game; dialog dismissed next frame
    };

    static ReconnectManager& Instance();

    // Session cache, populated during normal play.
    // generation: the Realm session the greeting's connection was made in (a stale one never gets here).
    void CacheServer(const wchar_t* ip, unsigned short port, uint64_t generation);
    void CacheCredentials(const wchar_t* username, const wchar_t* password);
    void CacheCharacter(const wchar_t* characterName);
    void ClearSession();
    bool HasSession() const { return m_hasSession; }

    // The game server the client connected to last (empty, port 0, before the first one).
    const wchar_t* GetServerIp() const
    {
        return m_serverIp;
    }
    unsigned short GetServerPort() const
    {
        return m_serverPort;
    }

    // The connection that found the server back, for the login scene to log in over
    // (null when there is none): it opened before the teardown and has received nothing
    // yet, so the server's greeting comes in the login scene.
    // present: there was a standby; verdict: why it was refused (Usable when it is handed over). A refused standby is
    // closed; the caller dials a fresh game server connection unless the verdict is StaleGeneration (the Realm
    // session is over: the reconnect gives up on the next update, no socket of the new Realm is touched).
    struct StandbyTake
    {
        std::unique_ptr<Connection> connection;
        bool present = false;
        StandbyVerdict verdict = StandbyVerdict::NotOpen;
    };
    StandbyTake TakeStandby();

    // Lifecycle.
    void RequestBegin();  // detector asks to start reconnect (begins probing)
    void Begin();         // performs the teardown between frames; the main loop calls it once m_beginPending is set
    void Update();        // per-frame driver (runs in the scene-update phase)
    void RequestCancel(); // dialog's Cancel button; processed by Update()

    // Read by ReconnectDialog.
    bool IsActive() const { return m_active || m_beginPending; }
    bool CanDialCachedSession() const;
    // The cached game server was learned in a Realm session that is over (the Realm switched since): the reconnect
    // has nothing to come back to and must end instead of retrying for ever.
    bool IsCachedSessionStale() const;
    void AbortWhenStale() { m_abortStale = true; } // ends the reconnect on the next Update
    Phase GetPhase() const { return m_phase; }
    int GetStepIndex() const;        // 1-based progress step for the bar
    static int GetStepCount();       // total steps the bar represents
    int GetCountdownSeconds() const; // seconds until the next attempt (Probing and Retrying)

private:
    ReconnectManager();
    ~ReconnectManager();

    void EnterPhase(Phase phase);
    void Abort();                     // give up -> back to the login screen
    double ElapsedMs() const;         // time spent in the current phase
    bool IsSocketAlive() const;
    bool TrySelectCachedCharacter();

    void UpdateProbing();
    void UpdateConnecting();
    void UpdateLoggingIn();
    void UpdateSelectingChar();
    void UpdateJoining();
    void UpdateRetrying();

    // Background connection to the game server (keeps the game rendered while waiting).
    void StartStandby();
    void PollStandby();

    bool m_active = false;
    bool m_beginPending = false;       // RequestBegin posted, Begin not yet run
    bool m_abortStale = false;         // the standby belonged to an older Realm session: give up on the next Update
    bool m_loginSent = false;          // the login of this attempt went out (one per attempt)
    bool m_cancelRequested = false;    // Cancel clicked, Abort not yet run
    bool m_abortAfterTeardown = false; // cancel during Probing: tear down, then abort
    bool m_hasSession = false;
    bool m_muHelperWasActive = false; // MU Helper state to restore after reconnect
    Phase m_phase = Phase::Idle;
    double m_phaseStartTime = 0.0;

    std::unique_ptr<Connection> m_standby; // connecting while the world stays on screen
    // What the standby was opened for: checked again when the login scene takes it over (StandbyCheck.h).
    wchar_t m_standbyIp[256] = {};
    unsigned short m_standbyPort = 0;
    ConnectionKind m_standbyKind = ConnectionKind::ConnectServer;
    uint64_t m_standbyGeneration = 0;

    wchar_t m_serverIp[256] = {};  // IPv4 literal or hostname
    unsigned short m_serverPort = 0;
    uint64_t m_realmGeneration = 0;
    wchar_t m_username[MAX_USERNAME_SIZE + 1] = {};
    wchar_t m_password[MAX_PASSWORD_SIZE + 1] = {};
    wchar_t m_characterName[MAX_USERNAME_SIZE + 1] = {};
};
