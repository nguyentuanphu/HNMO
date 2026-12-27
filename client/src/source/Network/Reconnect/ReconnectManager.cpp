#include "stdafx.h"
#include "ReconnectManager.h"

#include <algorithm>
#include <cmath>
#include <cwchar>
#include <iterator>

#include "Core/Platform/OneTimeLoginTicket.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Network/EndpointForLog.h"
#include "Network/Reconnect/LoginSceneReconnect.h"
#include "Network/Reconnect/Rediscovery.h"
#include "Network/Reconnect/StandbyCheck.h"
#include "Network/Server/ClientDeviceId.h"
#include "Network/Server/ConnectionInfoPacket.h"
#include "Network/Server/WSclient.h"   // SocketClient, ConnectForLogin, DeleteSocket,
                                       // ResetClientToLoginScene, protocol states
#include "Scenes/SceneCore.h"          // SceneFlag
#include "Scenes/SceneCommon.h"        // SelectedHero, MAX_CHARACTERS_PER_ACCOUNT
#include "Scenes/CharacterScene.h"     // StartGame
#include "Engine/Object/ZzzCharacter.h"// CharactersClient
#include "UI/Windows/LoginWin.h"       // g_LoginWin
#include "MUHelper/MuHelper.h"         // MUHelper::g_MuHelper
#include "UI/Chat/ChatMessages.h"
#include "I18N/All.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"

// Timing (milliseconds). WorldTime is the wall-clock ms timer the rest of the
// client uses for timeouts (see ZzzAI.cpp).
namespace
{
constexpr double PROBE_INTERVAL_MS = 5000.0;   // gap between background connects
constexpr double PROBE_TIMEOUT_MS = 2000.0;    // allow a background connect this long to open
constexpr double CONNECT_TIMEOUT_MS = 10000.0; // wait for the server hello
constexpr double LOGIN_TIMEOUT_MS = 10000.0;   // login -> character list
constexpr double RETRY_INTERVAL_MS = 5000.0;   // gap between re-login retries
constexpr double JOIN_TIMEOUT_MS = 30000.0;    // join request -> join answer
constexpr double SETTLED_MS = 30000.0;         // played on for this long, the next loss is a new one
constexpr int STEP_COUNT = 4;                  // progress-bar steps
}

extern double WorldTime;
extern int LogIn;
extern wchar_t LogInID[MAX_USERNAME_SIZE + 1];
extern BYTE Version[SIZE_PROTOCOLVERSION];
extern BYTE Serial[SIZE_PROTOCOLSERIAL + 1];

ReconnectManager& ReconnectManager::Instance()
{
    static ReconnectManager instance;
    return instance;
}

ReconnectManager::ReconnectManager() = default;
ReconnectManager::~ReconnectManager() = default;

ReconnectManager::StandbyTake ReconnectManager::TakeStandby()
{
    StandbyTake take;
    if (!m_standby)
    {
        return take;
    }
    take.present = true;

    // Log in over the standby only while it still is what it was opened for; otherwise drop it and let the login
    // scene dial a fresh game server connection (ownership moves out of the manager exactly once either way).
    const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    StandbyFacts facts;
    facts.state = m_standby->State();
    facts.handle = m_standby->GetHandle();
    facts.kind = m_standbyKind;
    facts.endpointMatchesCache =
        m_standbyPort == m_serverPort && wcscmp(m_standbyIp, m_serverIp) == 0;
    facts.generationCurrent = m_standbyGeneration == m_realmGeneration &&
                              (m_realmGeneration == 0 || cache.IsCurrentGeneration(m_realmGeneration));
    take.verdict = CheckStandby(facts);
    if (take.verdict != StandbyVerdict::Usable)
    {
        m_standby.reset();
        if (take.verdict == StandbyVerdict::StaleGeneration)
        {
            m_abortStale = true;
        }
        return take;
    }

    take.connection = std::move(m_standby);
    return take;
}

void ReconnectManager::CacheServer(const wchar_t* ip, unsigned short port, uint64_t generation, int serverId)
{
    if (ip == nullptr)
    {
        return;
    }

    // A connect to the cached server itself passes m_serverIp back in; copying a
    // string onto itself is undefined.
    if (ip != m_serverIp)
    {
        wcscpy_s(m_serverIp, _countof(m_serverIp), ip);
    }
    m_serverPort = port;

    m_kicked = false; // a new session

    // A server pick names the server; a reconnect's own dial or a map server change keeps the ID known for this
    // Realm session, and a greeting of another Realm session forgets it (an ID of the old list means nothing there).
    if (serverId >= 0)
    {
        m_serverId = serverId;
    }
    else if (generation != m_realmGeneration)
    {
        m_serverId = -1;
    }
    m_realmGeneration = generation;
}

void ReconnectManager::CacheCredentials(const wchar_t* username, const wchar_t* password)
{
    if (username == nullptr || password == nullptr)
    {
        return;
    }

    m_joinedAt.reset(); // the player signed in by hand
    wcscpy_s(m_username, _countof(m_username), username);
    WipePassword();
    wcscpy_s(m_password, _countof(m_password), password);
}

void ReconnectManager::WipePassword()
{
    std::fill(std::begin(m_password), std::end(m_password), L'\0');
}

void ReconnectManager::CacheCharacter(const wchar_t* characterName)
{
    if (characterName == nullptr)
    {
        return;
    }

    wcscpy_s(m_characterName, _countof(m_characterName), characterName);

    // A full session is only usable once we know the server, the account, and
    // the character to resume.
    m_hasSession = m_serverIp[0] != L'\0' && m_username[0] != L'\0' && m_characterName[0] != L'\0';
}

void ReconnectManager::ClearSession()
{
    Core::Platform::ClearOneTimeLoginTicket();
    m_hasSession = false;
    m_realmGeneration = 0;
    m_serverId = -1;
    m_serverIp[0] = L'\0';
    m_username[0] = L'\0';
    WipePassword();
    m_characterName[0] = L'\0';
}

void ReconnectManager::RequestBegin()
{
    Core::Platform::ClearOneTimeLoginTicket();
    if (m_active || m_beginPending || !m_hasSession)
    {
        return;
    }

    // Capture the MU Helper state now (at the moment of disconnect), before
    // anything in the reconnect can touch it, so it can be restored afterwards.
    m_muHelperWasActive = MUHelper::g_MuHelper.IsActive();

    // Don't tear the game down yet: keep the main scene rendering (frozen, since
    // no server data arrives) and connect to the server in the background. Only once
    // that connection opens do we tear down and re-login over it. This just sets state, so it's safe
    // to call from the render path.
    m_active = true;
    m_notice.reset();
    const bool isNewLoss = !m_joinedAt.has_value() || WorldTime - *m_joinedAt >= SETTLED_MS;
    m_joinedAt.reset();
    EnterPhase(Phase::Probing);
    if (isNewLoss)
    {
        m_loginsSent = 0;
        m_budget.Reset();
        // Connect straight away instead of waiting out the first interval, so a brief
        // blip recovers quickly.
        m_phaseStartTime = WorldTime - PROBE_INTERVAL_MS;
        return;
    }

    // The server let the player in and dropped them again: the same reconnect goes on, with what it has left.
    if (m_loginsSent >= MaxReconnectLogins)
    {
        GiveUp();
    }
}

void ReconnectManager::RequestReturnToLogin(LostIn where)
{
    if (m_active || m_beginPending)
    {
        return;
    }

    // As Cancel in the world: the teardown runs between frames (Begin), then Abort.
    m_notice = NoticeAfterLoss(where, m_kicked);
    m_kicked = false;
    m_active = true;
    m_phase = Phase::Probing;
    m_abortAfterTeardown = true;
    m_beginPending = true;
}

void ReconnectManager::NoteKicked()
{
    ClearSession();
    if (m_active)
    {
        // A reconnect is on its way back: there is nothing left to come back to. The packet came over the connection
        // that ends with it, so Update() ends it.
        m_notice = LossNotice::Kicked;
        m_cancelRequested = true;
        return;
    }
    m_kicked = true;
}

void ReconnectManager::NoteClientOutdated()
{
    if (!m_active)
    {
        return;
    }

    mu::log::Get("network")->info("NET: reconnect ended: the server needs a newer client");
    End();
}

bool ReconnectManager::HandleLoginRefusal(uint8_t result)
{
    if (!m_active || m_phase != Phase::LoggingIn)
    {
        return false;
    }

    if (TriesAgainAfterRefusal(result, m_loginsSent))
    {
        return true; // UpdateLoggingIn tries again after its timeout
    }

    // The connection stays for a login by hand, as after any refused login on this screen.
    mu::log::Get("network")->info("NET: reconnect ended: login refused ({}) after {} tries", result, m_loginsSent);
    End();
    return false;
}

void ReconnectManager::Begin()
{
    // Runs between frames once the background connection found the server back. The
    // teardown (ReleaseMainData etc.) must run here, not mid-render.
    if (!m_beginPending)
    {
        // Called on every frame: nothing may be changed here, or the website's login ticket
        // is gone before the player reaches a server.
        return;
    }

    m_beginPending = false;
    Core::Platform::ClearOneTimeLoginTicket();

    if (!m_active)
    {
        return;
    }

    // Tear the live session down to a clean login state.
    // ResetClientToLoginScene() switches to LOG_IN_SCENE, and this frame's
    // CreateLogInScene() takes over the background connection to the cached game
    // server while this reconnect is active. After a failed login there is none.
    ResetClientToLoginScene();

    // Cancel pressed while probing, or a kick just now: stop here at the login screen.
    if (m_abortAfterTeardown || m_cancelRequested)
    {
        m_abortAfterTeardown = false;
        Abort();
        return;
    }

    EnterPhase(m_standby ? Phase::Connecting : Phase::Retrying);
}

void ReconnectManager::RequestCancel()
{
    Core::Platform::ClearOneTimeLoginTicket();
    if (!m_active)
    {
        return;
    }

    // Processed by Update() (scene-update phase) so the teardown never runs from
    // the dialog's render call.
    m_cancelRequested = true;
}

void ReconnectManager::Update()
{
    if (m_cancelRequested)
    {
        m_cancelRequested = false;
        if (m_active)
        {
            LeaveForLoginScreen();
        }
        return;
    }

    if (m_abortStale)
    {
        m_abortStale = false;
        if (m_active)
        {
            m_notice = m_notice.value_or(LossNotice::SignInAgain);
            LeaveForLoginScreen();
        }
        return;
    }

    // With m_beginPending the teardown comes next, between frames (Begin).
    if (!m_active || m_beginPending)
    {
        return;
    }

    switch (m_phase)
    {
    case Phase::Probing:        UpdateProbing();       break;
    case Phase::Connecting:     UpdateConnecting();    break;
    case Phase::LoggingIn:      UpdateLoggingIn();     break;
    case Phase::SelectingChar:  UpdateSelectingChar(); break;
    case Phase::Joining:        UpdateJoining();       break;
    case Phase::Retrying:       UpdateRetrying();      break;
    case Phase::Rediscovering:  UpdateRediscovering(); break;
    default:                                           break;
    }
}

void ReconnectManager::UpdateProbing()
{
    if (!m_standby)
    {
        if (ElapsedMs() >= PROBE_INTERVAL_MS)
        {
            StartStandby();
        }
        return;
    }

    PollStandby();
}

bool ReconnectManager::IsCachedSessionStale() const
{
    return IsStaleRealmSession(
        m_realmGeneration,
        GameLogic::SeasonNine::RealmSessionCache::Instance().IsCurrentGeneration(m_realmGeneration));
}

bool ReconnectManager::CanDialCachedSession() const
{
    const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    if (m_realmGeneration != 0 && !cache.IsCurrentGeneration(m_realmGeneration))
    {
        return false;
    }
    return cache.CanDialConnectEndpoint(cache.ActiveRealm());
}

void ReconnectManager::StartStandby()
{
    if (IsCachedSessionStale())
    {
        m_abortStale = true;
        return;
    }
    if (!CanDialCachedSession())
    {
        OnFailedDial(Phase::Probing);
        return;
    }
    // The cached address works both as an IP literal and as a host name.
    m_standbyKind = ConnectionKind::GameServer;
    m_standbyPort = m_serverPort;
    m_standbyGeneration = m_realmGeneration;
    wcscpy_s(m_standbyIp, _countof(m_standbyIp), m_serverIp);
    m_standby = OpenConnectionForLater(m_serverIp, m_serverPort, m_standbyKind);
    m_phaseStartTime = WorldTime;
    if (!m_standby)
    {
        OnFailedDial(Phase::Probing);
    }
}

void ReconnectManager::PollStandby()
{
    if (!m_standby)
    {
        if (ElapsedMs() > PROBE_TIMEOUT_MS)
        {
            EnterPhase(Phase::Probing);
        }
        return;
    }
    switch (m_standby->State())
    {
    case Network::ConnectionState::Connecting:
        if (ElapsedMs() > PROBE_TIMEOUT_MS)
        {
            m_standby.reset();
            OnFailedDial(Phase::Probing); // no answer in time; try again later (or ask where it went)
        }
        return;
    case Network::ConnectionState::Open:
        // Server is up - defer to Begin() (called by the main loop each
        // frame) to tear down and re-login between frames, over this connection.
        m_budget.OnServerAnswered();
        m_beginPending = true;
        return;
    case Network::ConnectionState::Closed:
        m_standby.reset();
        OnFailedDial(Phase::Probing);
        return;
    }
}

void ReconnectManager::UpdateConnecting()
{
    if (!IsSocketAlive())
    {
        OnFailedDial(Phase::Retrying); // closed before the greeting: the game server did not answer
        return;
    }

    // The game server answers a fresh connection with its hello packet, which
    // ReceiveJoinServer turns into RECEIVE_JOIN_SERVER_SUCCESS (LogIn was reset
    // to 0 by the teardown, so it takes the login branch).
    if (CurrentProtocolState == RECEIVE_JOIN_SERVER_SUCCESS)
    {
        // The greeting arrived over a connection dialled for a Realm session: if that session is no longer the
        // current one, the credentials stay home and the connection is dialled again (or not, see UpdateRetrying).
        if (IsCachedSessionStale())
        {
            m_abortStale = true;
            return;
        }
        if (!CanDialCachedSession())
        {
            DeleteSocket();
            OnFailedDial(Phase::Retrying);
            return;
        }

        // One login per attempt, only over the connection that was greeted and is still open.
        if (CanSendReconnectLogin(SocketClient->State(), SocketClient->GetHandle(), m_loginSent))
        {
            SendCachedLogin();
            return;
        }
    }

    if (ElapsedMs() > CONNECT_TIMEOUT_MS)
    {
        OnFailedDial(Phase::Retrying); // no greeting in time
    }
}

void ReconnectManager::SendCachedLogin()
{
    m_budget.OnServerAnswered();
    m_loginSent = true;
    ++m_loginsSent;

    g_LoginWin.Show(false);

    LogIn = 1;
    wcscpy_s(LogInID, _countof(LogInID), m_username);
    SyncSkillCooldownAccount(LogInID);
    CurrentProtocolState = REQUEST_LOG_IN;
    SendClientDeviceId();
    SocketClient->ToGameServer()->SendLogin(m_username, m_password, Version, Serial);

    EnterPhase(Phase::LoggingIn);
}

void ReconnectManager::OnFailedLogin()
{
    if (m_loginsSent >= MaxReconnectLogins)
    {
        GiveUp();
        return;
    }

    if (SceneFlag != LOG_IN_SCENE)
    {
        // The login got as far as another scene. Begin() tears that down between frames, and the next try follows.
        // The connection stays until then: the teardown closes it.
        m_beginPending = true;
        return;
    }

    // Without its connection a late answer can't reach the next attempt, and with LogIn back at 0 that attempt's
    // greeting is one for a login again.
    DeleteSocket();
    LogIn = 0;
    CurrentProtocolState = REQUEST_JOIN_SERVER;
    EnterPhase(Phase::Retrying);
}

void ReconnectManager::UpdateLoggingIn()
{
    if (!IsSocketAlive())
    {
        OnFailedLogin();
        return;
    }

    // On login success the login-scene loop (NewMoveLogInScene) requests the
    // character list and switches to the character scene on its own. Wait for
    // the list to arrive.
    if (SceneFlag == CHARACTER_SCENE && CurrentProtocolState == RECEIVE_CHARACTERS_LIST)
    {
        EnterPhase(Phase::SelectingChar);
        return;
    }

    // No progress: most often the server still has the old session marked
    // "logged in" right after the crash and rejects the re-login. Retry - it
    // clears within a few seconds. (The player can Cancel if credentials are
    // genuinely wrong.)
    if (ElapsedMs() > LOGIN_TIMEOUT_MS)
    {
        OnFailedLogin();
    }
}

void ReconnectManager::UpdateSelectingChar()
{
    if (!IsSocketAlive())
    {
        OnFailedLogin();
        return;
    }

    if (TrySelectCachedCharacter())
    {
        EnterPhase(Phase::Joining);
        return;
    }

    // The character is gone (deleted on another client?) or blocked (StartGame
    // said so) - the player picks from the list, over this connection.
    End();
}

void ReconnectManager::UpdateJoining()
{
    // The world is on screen before the server let the character in.
    if (SceneFlag == MAIN_SCENE && CurrentProtocolState == RECEIVE_JOIN_MAP_SERVER)
    {
        // Back in the world exactly where we left off.
        if (m_muHelperWasActive)
        {
            // Resume the client-side MU Helper so its state matches what the
            // player left running (and so the stop toggle works again).
            MUHelper::g_MuHelper.Start();
            m_muHelperWasActive = false;
        }

        // The dialog can be up for a fraction of a second; this line stays in the chat to say what happened.
        UI::Chat::PostSystem(I18N::Game::ReconnectedAfterConnectionLost, mu::ui::window::TYPE_SYSTEM_MESSAGE);
        SyncAccountLanguageToGameServer();
        m_active = false;
        m_phase = Phase::Idle;
        m_joinedAt = WorldTime;
        return;
    }

    if (CurrentProtocolState != REQUEST_JOIN_MAP_SERVER)
    {
        m_phaseStartTime = WorldTime; // the world still loads, however long that takes; the request follows it
    }
    if (!IsSocketAlive() || ElapsedMs() > JOIN_TIMEOUT_MS)
    {
        OnFailedLogin();
    }
}

void ReconnectManager::UpdateRetrying()
{
    if (IsCachedSessionStale())
    {
        // A realm switch already updated RealmSessionCache without calling Abort(); end reconnect
        // without killing whatever SocketClient the new realm opened.
        End();
        if (SceneFlag == LOG_IN_SCENE && LogIn == 0)
        {
            LoginSceneReconnect::Instance().ReturnedAfterLoss(LossNotice::SignInAgain);
        }
        return;
    }

    if (SceneFlag == MAIN_SCENE)
    {
        EnterPhase(Phase::Joining);
        return;
    }
    if (SceneFlag == CHARACTER_SCENE && CurrentProtocolState == RECEIVE_CHARACTERS_LIST)
    {
        EnterPhase(Phase::SelectingChar);
        return;
    }
    if (SceneFlag != LOG_IN_SCENE || LogIn != 0)
    {
        // A login that isn't this reconnect's is under way: leave its connection alone while it can still go through.
        if (!IsSocketAlive() || ElapsedMs() > LOGIN_TIMEOUT_MS)
        {
            OnFailedLogin();
        }
        return;
    }

    if (ElapsedMs() < RETRY_INTERVAL_MS)
    {
        return;
    }

    if (!CanDialCachedSession())
    {
        OnFailedDial(Phase::Retrying);
        return;
    }

    // Already torn down (Begin ran once); just re-open the socket and let the
    // Connecting phase re-drive the login. ConnectForLogin resets the protocol
    // state so the server hello is treated as a fresh login rather than a map change.
    if (ConnectForLogin(m_serverIp, m_serverPort, ConnectionKind::GameServer))
    {
        EnterPhase(Phase::Connecting);
        return;
    }

    OnFailedDial(Phase::Retrying);  // server not reachable this time; wait and retry (or ask where it went)
}

void ReconnectManager::OnFailedDial(Phase returnPhase)
{
    switch (m_budget.OnFailedDial())
    {
    case AfterFailedDial::DialAgain:
        EnterPhase(returnPhase);
        return;
    case AfterFailedDial::Rediscover:
        StartRediscovery(returnPhase);
        return;
    case AfterFailedDial::GiveUp:
        GiveUp();
        return;
    }
}

void ReconnectManager::ResumeDialling(Phase phase)
{
    EnterPhase(phase);
    // The next dial is due now, not one interval later: the rediscovery already took its time.
    m_phaseStartTime = WorldTime - (phase == Phase::Probing ? PROBE_INTERVAL_MS : RETRY_INTERVAL_MS);
}

void ReconnectManager::StartRediscovery(Phase returnPhase)
{
    m_rediscoveryReturn = returnPhase;
    const int round = m_budget.Rediscoveries();

    if (IsCachedSessionStale())
    {
        m_abortStale = true;
        return;
    }

    const bool haveHost = szServerIpAddress != nullptr && szServerIpAddress[0] != L'\0';
    const bool connectIsGame = ClassifyEndpointKind(g_ServerPort, g_ServerRole) == ConnectionKind::GameServer;
    const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    if (!CanRediscover(m_serverId, haveHost, g_ServerPort, connectIsGame) ||
        !cache.CanDialConnectEndpoint(cache.ActiveRealm()))
    {
        mu::log::Get("network")->info(
            "NET: reconnect rediscovery {}/{} skipped (server id {}, no connect server to ask); dialling {} again",
            round, MaxRediscoveries, m_serverId,
            Network::DescribeEndpointForLog(mu_wchar_to_utf8(m_serverIp), m_serverPort));
        ResumeDialling(returnPhase);
        return;
    }

    m_rediscoveryGeneration = m_realmGeneration;
    m_rediscoveryAsked = false;
    m_rediscoveryAnswered = false;
    m_rediscoveryDecoded = false;
    m_rediscoveredHost.clear();
    m_rediscoveredPort = 0;

    // By the connect server's original host (config.ini or the launcher's /u), so the OS resolves a name again.
    // A connect server connection is not encrypted, and it never carries a login.
    m_rediscovery = OpenConnectionForLater(szServerIpAddress, g_ServerPort, ConnectionKind::ConnectServer);
    if (!m_rediscovery)
    {
        ResumeDialling(returnPhase);
        return;
    }
    m_rediscovery->StartReceiving();
    mu::log::Get("network")->info(
        "NET: reconnect rediscovery {}/{}: {} did not answer {} times; asking the connect server {} for server {}",
        round, MaxRediscoveries, Network::DescribeEndpointForLog(mu_wchar_to_utf8(m_serverIp), m_serverPort),
        RediscoveryDialsBefore, Network::DescribeEndpointForLog(mu_wchar_to_utf8(szServerIpAddress), g_ServerPort),
        m_serverId);
    EnterPhase(Phase::Rediscovering);
}

bool ReconnectManager::HandleRediscoveryPacket(int32_t connectionId, const unsigned char* data, int32_t size)
{
    if (!m_rediscovery || m_rediscovery->GetId() != connectionId)
    {
        return false;
    }

    using namespace Network::ConnectServerPackets;
    const std::size_t length = size > 0 ? static_cast<std::size_t>(size) : 0;
    switch (ClassifyConnectServerReply(data, length))
    {
    case ConnectServerReply::Hello:
        // The connect server greets on connect and again after each answer: ask once.
        if (!m_rediscoveryAsked && !m_rediscoveryAnswered)
        {
            m_rediscoveryAsked = true;
            m_rediscovery->ToConnectServer()->SendConnectionInfoRequest(static_cast<uint16_t>(m_serverId));
        }
        break;
    case ConnectServerReply::ConnectionInfo:
        if (m_rediscoveryAsked && !m_rediscoveryAnswered)
        {
            ConnectionInfo info;
            const auto error = DecodeConnectionInfo(data, length, info);
            m_rediscoveryAnswered = true;
            m_rediscoveryDecoded = error == ConnectionInfoError::None;
            if (m_rediscoveryDecoded)
            {
                m_rediscoveredHost = info.host;
                m_rediscoveredPort = info.port;
            }
            else
            {
                mu::log::Get("network")->info("NET: reconnect rediscovery: malformed ConnectionInfo ({}, {} bytes)",
                                              DescribeConnectionInfoError(error), size);
            }
        }
        break;
    case ConnectServerReply::ServerList:
    case ConnectServerReply::Busy:
        // The server ID is not listed (down, or gone) or the server is full: nothing to dial from here.
        if (m_rediscoveryAsked && !m_rediscoveryAnswered)
        {
            m_rediscoveryAnswered = true;
            m_rediscoveryDecoded = false;
            mu::log::Get("network")->info("NET: reconnect rediscovery: server {} is not available on the connect server",
                                          m_serverId);
        }
        break;
    case ConnectServerReply::Other:
        break;
    }
    return true;
}

void ReconnectManager::UpdateRediscovering()
{
    if (IsCachedSessionStale())
    {
        m_rediscovery.reset();
        m_abortStale = true;
        return;
    }

    if (!m_rediscoveryAnswered)
    {
        const bool closed = !m_rediscovery || m_rediscovery->State() == Network::ConnectionState::Closed;
        if (closed || ElapsedMs() > RediscoveryTimeoutMs)
        {
            mu::log::Get("network")->info("NET: reconnect rediscovery: the connect server {} did not answer ({})",
                                          Network::DescribeEndpointForLog(mu_wchar_to_utf8(szServerIpAddress),
                                                                          g_ServerPort),
                                          closed ? "closed" : "timeout");
            FinishRediscovery();
        }
        return;
    }

    const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    RediscoveryFacts facts;
    facts.decoded = m_rediscoveryDecoded;
    facts.reconnectActive = m_active && !m_cancelRequested;
    facts.generationCurrent = m_rediscoveryGeneration == m_realmGeneration &&
                              !IsStaleRealmSession(m_rediscoveryGeneration,
                                                   cache.IsCurrentGeneration(m_rediscoveryGeneration));
    facts.sameEndpoint = m_rediscoveredPort == m_serverPort && m_rediscoveredHost == m_serverIp;

    switch (CheckRediscovery(facts))
    {
    case RediscoveryVerdict::Apply:
        mu::log::Get("network")->info(
            "NET: reconnect rediscovery: server {} moved from {} to {}", m_serverId,
            Network::DescribeEndpointForLog(mu_wchar_to_utf8(m_serverIp), m_serverPort),
            Network::DescribeEndpointForLog(mu_wchar_to_utf8(m_rediscoveredHost.c_str()), m_rediscoveredPort));
        // Same server ID, same Realm generation: only the address changes.
        CacheServer(m_rediscoveredHost.c_str(), m_rediscoveredPort, m_realmGeneration, m_serverId);
        FinishRediscovery();
        return;
    case RediscoveryVerdict::Unchanged:
        mu::log::Get("network")->info("NET: reconnect rediscovery: server {} is still at {}", m_serverId,
                                      Network::DescribeEndpointForLog(mu_wchar_to_utf8(m_serverIp), m_serverPort));
        FinishRediscovery();
        return;
    case RediscoveryVerdict::Malformed:
        FinishRediscovery();
        return;
    case RediscoveryVerdict::Inactive:
        m_rediscovery.reset();
        return;
    case RediscoveryVerdict::StaleGeneration:
        m_rediscovery.reset();
        m_abortStale = true;
        return;
    }
}

void ReconnectManager::FinishRediscovery()
{
    m_rediscovery.reset();
    ResumeDialling(m_rediscoveryReturn);
}

void ReconnectManager::GiveUp()
{
    Core::Platform::ClearOneTimeLoginTicket();
    mu::log::Get("network")->info(
        "NET: reconnect gave up on {} after {} logins and {} rediscoveries; back to the login screen",
        Network::DescribeEndpointForLog(mu_wchar_to_utf8(m_serverIp), m_serverPort), m_loginsSent,
        m_budget.Rediscoveries());
    m_notice = LossNotice::Disconnected;
    LeaveForLoginScreen();
}

bool ReconnectManager::TrySelectCachedCharacter()
{
    if (m_characterName[0] == L'\0' || CharactersClient == nullptr)
    {
        return false;
    }

    for (int i = 0; i < MAX_CHARACTERS_PER_ACCOUNT; ++i)
    {
        if (wcscmp(CharactersClient[i].ID, m_characterName) == 0)
        {
            SelectedHero = i;
            StartGame();   // -> LOADING_SCENE -> MAIN_SCENE (sends SelectCharacter)
            return SceneFlag != CHARACTER_SCENE; // a blocked character stays on the list
        }
    }

    return false;
}

void ReconnectManager::End()
{
    m_active = false;
    m_beginPending = false;
    m_cancelRequested = false;
    m_abortAfterTeardown = false;
    m_joinedAt.reset();
    m_phase = Phase::Idle;
    m_standby.reset();
    m_rediscovery.reset();
}

void ReconnectManager::LeaveForLoginScreen()
{
    if (SceneFlag == LOG_IN_SCENE)
    {
        Abort();
        return;
    }

    // The world or the character list is still there; its teardown must run
    // between frames (not mid-render): Begin() runs it, then Abort().
    m_standby.reset();
    m_rediscovery.reset();
    m_phase = Phase::Probing;
    m_abortAfterTeardown = true;
    m_beginPending = true;
}

void ReconnectManager::Abort()
{
    Core::Platform::ClearOneTimeLoginTicket();
    End();

    if (m_notice.has_value())
    {
        LoginSceneReconnect::Instance().ReturnedAfterLoss(*m_notice);
        m_notice.reset();
    }

    // Begin() already released the in-game data, so this only needs to land on a
    // usable login screen and reconnect to the server for a manual login. It
    // runs from Update() (scene-update phase), so the light scene reset is safe.
    // Only tear down the socket if it still belongs to the cached (stale) realm session; if a realm
    // switch opened a new ConnectForLogin socket in the current generation, leave that socket intact.
    const bool ownsCurrentSocket = !IsCachedSessionStale();
    if (ownsCurrentSocket)
    {
        DeleteSocket();
        g_sceneInit.ResetForDisconnect();
        SceneFlag = LOG_IN_SCENE;
        LogIn = 0;
        CurrentProtocolState = REQUEST_JOIN_SERVER;
    }
}

void ReconnectManager::EnterPhase(Phase phase)
{
    if (phase == Phase::Connecting || phase == Phase::Retrying || phase == Phase::Probing)
    {
        m_loginSent = false; // a new attempt
    }
    m_phase = phase;
    m_phaseStartTime = WorldTime;
}

double ReconnectManager::ElapsedMs() const
{
    return WorldTime - m_phaseStartTime;
}

bool ReconnectManager::IsSocketAlive() const
{
    return SocketClient != nullptr && SocketClient->State() != Network::ConnectionState::Closed;
}

int ReconnectManager::GetStepCount()
{
    return STEP_COUNT;
}

int ReconnectManager::GetStepIndex() const
{
    switch (m_phase)
    {
    // Probing/Retrying/Connecting share a step so the bar doesn't jump forward
    // and snap back when a connect attempt fails and retries.
    case Phase::Probing:        return 1;
    case Phase::Retrying:       return 1;
    case Phase::Connecting:     return 1;
    case Phase::Rediscovering:  return 1;
    case Phase::LoggingIn:      return 2;
    case Phase::SelectingChar:  return 3;
    case Phase::Joining:        return 4;
    default:                    return 0;
    }
}

int ReconnectManager::GetCountdownSeconds() const
{
    // Seconds until the next attempt, for the dialog's "retrying in N" text.
    double interval = 0.0;
    if (m_phase == Phase::Probing && !m_standby)
    {
        interval = PROBE_INTERVAL_MS;
    }
    else if (m_phase == Phase::Retrying)
    {
        interval = RETRY_INTERVAL_MS;
    }
    else
    {
        return 0;
    }

    const double remainingMs = interval - ElapsedMs();
    if (remainingMs <= 0.0)
    {
        return 0;
    }

    return static_cast<int>(std::ceil(remainingMs / 1000.0));
}
