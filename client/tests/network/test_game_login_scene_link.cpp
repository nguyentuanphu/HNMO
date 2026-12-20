// doctest unit tests for the game's side of the login screen's reconnect and login-window input gate,
// and for the music the login screen plays.
//
// GameLoginSceneLink reads the login scene's windows and protocol state to tell
// LoginSceneReconnect which server the screen waits for, and whether the server
// list is up. These cases set those globals the way the screen leaves them.
//
// Run: ctest --test-dir <build directory> --build-config Release -R "Game login scene link"

#include "stdafx.h"

#include "doctest.h"

#include "Character/CharMakeWin.h"
#include "Core/Globals/_enum.h"
#include "Core/Input/Input.h"
#include "Core/Platform/IPlatformAudio.h"
#include "Network/Reconnect/GameLoginSceneLink.h"
#include "Network/Server/WSclient.h" // CurrentProtocolState and its states
#include "Scenes/LoginScene.h"
#include "UI/Core/SceneUICoordinator.h"
#include "UI/Core/WindowCommon.h"
#include "UI/Windows/CreditWin.h"
#include "UI/Windows/LoginMainWin.h"
#include "UI/Windows/LoginWin.h"
#include "UI/Windows/MsgWin.h"
#include "UI/Windows/RememberPasswordPrompt.h"
#include "UI/Windows/ServerSelWin.h"
#include "UI/Windows/SysMenuWin.h"

#include "Dotnet/Connection.h"
#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "Network/IncomingPacketQueue.h"
#include "Network/Reconnect/LoginSceneReconnect.h"
#include "Network/Reconnect/ReconnectManager.h"

#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <memory>
#include <string>
#include <system_error>
#include <thread>
#include <vector>

#ifdef _WIN32
#include <winsock2.h>
#else
#include <arpa/inet.h>
#include <netinet/in.h>
#include <stdlib.h>
#include <sys/select.h>
#include <sys/socket.h>
#include <unistd.h>
#endif

extern BOOL g_bGameServerConnected;
extern bool g_bWndActive;
extern int LogIn;
extern wchar_t LogInID[MAX_USERNAME_SIZE + 1];
extern BYTE Version[SIZE_PROTOCOLVERSION];

void ReceiveJoinServer(const BYTE* ReceiveBuffer);

namespace
{
// A login screen with all its windows hidden (they start out shown); puts the
// globals back afterwards.
class LoginScreen
{
public:
    LoginScreen()
    {
        HideWindows();
    }

    ~LoginScreen()
    {
        HideWindows();
        g_ServerSelWin.ShutdownLauncherInfoFetch();
        CurrentProtocolState = m_protocolState;
        g_bGameServerConnected = m_gameServerConnected;
    }

    LoginScreen(const LoginScreen&) = delete;
    LoginScreen& operator=(const LoginScreen&) = delete;

    GameLoginSceneLink link;

private:
    static void HideWindows()
    {
        g_ServerSelWin.Show(false);
        g_CreditWin.Show(false);
        g_LoginWin.Show(false);
        g_MsgWin.Show(false);
    }

    int m_protocolState = CurrentProtocolState;
    BOOL m_gameServerConnected = g_bGameServerConnected;
};

// An audio backend that keeps one music track the way the real one does: asking for the
// track that plays starts nothing, any other track replaces it from its start. Logs each start.
class MusicLog final : public mu::IPlatformAudio
{
public:
    std::vector<std::string> starts;

    bool Initialize() override
    {
        return true;
    }
    void Shutdown() override {}
    void LoadSound(ESound, const wchar_t*, int, bool) override {}
    bool PlaySound(ESound, const void*, bool) override
    {
        return true;
    }
    void StopSound(ESound, bool) override {}
    void AllStopSound() override {}
    void ReleaseSound(ESound) override {}
    void Set3DSoundPosition() override {}
    void SetVolume(ESound, long) override {}
    void SetMasterVolume(long) override {}
    void PlayMusic(const char* name, bool enforce) override
    {
        if (!enforce && m_track == name)
            return;
        m_track = name;
        starts.emplace_back(name);
    }
    void StopMusic(const char* name, bool enforce) override
    {
        if (enforce || name == nullptr || m_track == name)
            m_track.clear();
    }
    bool IsEndMusic() override
    {
        return m_track.empty();
    }
    int GetMusicPosition() override
    {
        return 0;
    }
    void SetBGMVolume(float) override {}
    void SetSFXVolume(float) override {}
    float GetBGMVolume() const override
    {
        return 1.0f;
    }
    float GetSFXVolume() const override
    {
        return 1.0f;
    }

private:
    std::string m_track;
};

// Puts a MusicLog in as the audio backend, with the music on; puts both back afterwards.
class MusicScope
{
public:
    MusicScope()
    {
        g_platformAudio = &log;
        m_MusicOnOff = 1;
    }

    ~MusicScope()
    {
        g_platformAudio = m_backend;
        m_MusicOnOff = m_musicOnOff;
    }

    MusicScope(const MusicScope&) = delete;
    MusicScope& operator=(const MusicScope&) = delete;

    MusicLog log;

private:
    mu::IPlatformAudio* m_backend = g_platformAudio;
    int m_musicOnOff = m_MusicOnOff;
};
} // namespace

TEST_SUITE("Game login scene link")
{
    TEST_CASE("hidden and released login windows do not handle keys")
    {
        UI::Login::ClearRememberPasswordChoice();
        REQUIRE_FALSE(CSceneUICoordinator::Instance().WasSysMenuToggledByEscThisFrame());

        // Only change visibility flags: opening real dialogs also changes input and preview state.
        struct Modals
        {
            std::array<mu::ui::window::CObject*, 4> windows{&g_CharMakeWin, &g_CreditWin, &g_MsgWin, &g_SysMenuWin};
            std::array<bool, 4> visible{};

            Modals()
            {
                for (std::size_t i = 0; i < windows.size(); ++i)
                {
                    visible[i] = windows[i]->IsVisible();
                    windows[i]->mu::ui::window::CObject::Show(false);
                }
            }

            ~Modals()
            {
                for (std::size_t i = 0; i < windows.size(); ++i)
                    windows[i]->mu::ui::window::CObject::Show(visible[i]);
            }
        } modals;

        class LoginWindow : public CLoginWin
        {
        public:
            int keyUpdates = 0;

        protected:
            bool UpdateWhileActive() override
            {
                ++keyUpdates;
                return true;
            }
        } window;

        window.Show(false);
        window.Update();
        CHECK(window.keyUpdates == 0);

        window.Show(true);
        window.Update();
        CHECK(window.keyUpdates == 1);

        int expectedKeyUpdates = 1;
        for (mu::ui::window::CObject* modal : modals.windows)
        {
            modal->mu::ui::window::CObject::Show(true);
            // Character creation owns a different scene, where login itself must be hidden.
            window.Show(modal != &g_CharMakeWin);
            window.Update();
            CHECK(window.keyUpdates == expectedKeyUpdates);

            modal->mu::ui::window::CObject::Show(false);
            window.Show(true);
            window.Update();
            ++expectedKeyUpdates;
            CHECK(window.keyUpdates == expectedKeyUpdates);
        }

        window.Show(false);
        window.Update();
        CHECK(window.keyUpdates == expectedKeyUpdates);

        window.Show(true);
        window.Release();
        CHECK_FALSE(window.IsVisible());
        window.Update();
        CHECK(window.keyUpdates == expectedKeyUpdates);
    }

    TEST_CASE("scene-window release clears the visible flag")
    {
        const bool loginMainWasVisible = g_LoginMainWin.IsVisible();
        const bool serverListWasVisible = g_ServerSelWin.IsVisible();
        const bool creditsWereVisible = g_CreditWin.IsVisible();

        g_LoginMainWin.mu::ui::window::CObject::Show(true);
        g_ServerSelWin.mu::ui::window::CObject::Show(true);
        g_CreditWin.mu::ui::window::CObject::Show(true);

        g_LoginMainWin.Release();
        g_ServerSelWin.Release();
        g_CreditWin.Release();

        CHECK_FALSE(g_LoginMainWin.IsVisible());
        CHECK_FALSE(g_ServerSelWin.IsVisible());
        CHECK_FALSE(g_CreditWin.IsVisible());

        g_LoginMainWin.mu::ui::window::CObject::Show(loginMainWasVisible);
        g_ServerSelWin.mu::ui::window::CObject::Show(serverListWasVisible);
        g_CreditWin.mu::ui::window::CObject::Show(creditsWereVisible);
    }

    TEST_CASE("hidden credits do not close on Escape")
    {
        struct CloseObserved
        {
        };

        class CreditWindow : public CCreditWin
        {
        public:
            void Show(bool show) override
            {
                if (!show)
                    throw CloseObserved{};
                CCreditWin::Show(show);
            }
        } window;

        struct InputStateGuard
        {
            using KeyState = mu::ui::window::CNewKeyInput::KEY_STATE;

            bool wasActive = g_bWndActive;
            bool wasTextEditMode = false;
            KeyState previousEscapeState = KeyState::KEY_NONE;

            InputStateGuard()
            {
                g_bWndActive = true;
                wasTextEditMode = CInput::Instance().IsTextEditMode();
                CInput::Instance().SetTextEditMode(false);
                auto* input = g_pNewKeyInput;
                if (input->IsPress(VK_ESCAPE))
                    previousEscapeState = KeyState::KEY_PRESS;
                else if (input->IsRepeat(VK_ESCAPE))
                    previousEscapeState = KeyState::KEY_REPEAT;
                else if (input->IsRelease(VK_ESCAPE))
                    previousEscapeState = KeyState::KEY_RELEASE;
                input->SetKeyState(VK_ESCAPE, KeyState::KEY_PRESS);
            }

            ~InputStateGuard()
            {
                g_pNewKeyInput->SetKeyState(VK_ESCAPE, previousEscapeState);
                CInput::Instance().SetTextEditMode(wasTextEditMode);
                g_bWndActive = wasActive;
            }
        } inputState;

        window.mu::ui::window::CObject::Show(false);
        REQUIRE_FALSE(window.IsVisible());
        REQUIRE(CInput::Instance().IsKeyDown(VK_ESCAPE));

        // The override throws before CloseWin can reach reconnect or music-switch side effects.
        bool updateResult = false;
        CHECK_NOTHROW(updateResult = window.Update());
        CHECK(updateResult);
        CHECK_FALSE(window.IsVisible());
        CHECK(CInput::Instance().IsKeyDown(VK_ESCAPE));
    }

    TEST_CASE("an empty screen waits for the server of the step it took")
    {
        LoginScreen screen;

        CurrentProtocolState = REQUEST_JOIN_SERVER; // before the first list, or after a server pick
        CHECK(screen.link.AwaitedServer() == LoginServer::Connect);

        CurrentProtocolState = REQUEST_LOG_IN; // the login went out
        CHECK(screen.link.AwaitedServer() == LoginServer::Game);
    }

    TEST_CASE("a screen with something to click waits for no server")
    {
        LoginScreen screen;
        CurrentProtocolState = REQUEST_LOG_IN;

        g_ServerSelWin.Show(true);
        CHECK_FALSE(screen.link.AwaitedServer().has_value());
        g_ServerSelWin.Show(false);

        g_LoginWin.Show(true);
        CHECK_FALSE(screen.link.AwaitedServer().has_value());
        g_LoginWin.Show(false);

        g_MsgWin.Show(true);
        CHECK_FALSE(screen.link.AwaitedServer().has_value());
    }

    TEST_CASE("the server list counts as shown only over the connect server")
    {
        LoginScreen screen;
        g_bGameServerConnected = FALSE;
        CHECK_FALSE(screen.link.IsServerListShown());

        g_ServerSelWin.Show(true);
        CHECK(screen.link.IsServerListShown());

        // A list left up while a game server is connected doesn't get refreshed:
        // the game server doesn't answer a list request.
        g_bGameServerConnected = TRUE;
        CHECK_FALSE(screen.link.IsServerListShown());
    }

    TEST_CASE("the connection goes to the server the last connect named")
    {
        LoginScreen screen;
        g_bGameServerConnected = FALSE;
        CHECK(screen.link.ConnectedServer() == LoginServer::Connect);

        g_bGameServerConnected = TRUE; // a server pick or ConnectForLogin to the game server
        CHECK(screen.link.ConnectedServer() == LoginServer::Game);
    }

    TEST_CASE("a game server is told by its port")
    {
        // The fallback for an endpoint that only came as host and port (a launcher's command line, a config.ini
        // that declares no ServerRole).
        CHECK_FALSE(IsGameServerPort(44405)); // HNMO's connect server
        CHECK_FALSE(IsGameServerPort(0xAD00));
        CHECK_FALSE(IsGameServerPort(0xADFF));
        CHECK(IsGameServerPort(0xAD00 - 1));
        CHECK(IsGameServerPort(0xADFF + 1));
        CHECK(IsGameServerPort(55901)); // HNMO's first game server
    }

    TEST_CASE("a declared server role beats the port range")
    {
        // A connect server behind a proxy or on a custom port is declared in config.ini (ServerRole), so it is not
        // dialled as a game server (its login would then go out unencrypted).
        CHECK(ClassifyEndpointKind(46005, 1) == ConnectionKind::ConnectServer);
        CHECK(ClassifyEndpointKind(44440, 2) == ConnectionKind::GameServer);
        CHECK(ClassifyEndpointKind(44426, 2) == ConnectionKind::GameServer);
        // Not declared: the port range decides, as before.
        CHECK(ClassifyEndpointKind(44405, 0) == ConnectionKind::ConnectServer);
        CHECK(ClassifyEndpointKind(55901, 0) == ConnectionKind::GameServer);
        CHECK(ClassifyEndpointKind(46005, 0) == ConnectionKind::GameServer);
    }

    TEST_CASE("no failure message is up on a fresh screen")
    {
        LoginScreen screen;
        CHECK_FALSE(screen.link.IsFailureShown());
        screen.link.HideFailure(); // nothing to close
        CHECK_FALSE(g_MsgWin.IsVisible());
    }

    TEST_CASE("the credits play their own theme, and the login theme comes back when they close")
    {
        LoginScreen screen;
        MusicScope music;

        // The scene asks for its track every frame; two frames per screen.
        PlayLogInSceneMusic();
        PlayLogInSceneMusic();
        g_CreditWin.mu::ui::window::CObject::Show(true);
        PlayLogInSceneMusic();
        PlayLogInSceneMusic();
        g_CreditWin.mu::ui::window::CObject::Show(false);
        PlayLogInSceneMusic();
        PlayLogInSceneMusic();

        // One start per screen: no track starts over while its screen is up.
        const std::vector<std::string> expected{MUSIC_LOGIN_THEME, MUSIC_MUTHEME, MUSIC_LOGIN_THEME};
        CHECK(music.log.starts == expected);
    }

    TEST_CASE("a login that goes through with the credits open takes the login theme to the character select")
    {
        LoginScreen screen;
        MusicScope music;

        // The login was sent, and the credits were opened before its answer came.
        CurrentProtocolState = REQUEST_LOG_IN;
        g_CreditWin.mu::ui::window::CObject::Show(true);
        PlayLogInSceneMusic();
        PlayLogInSceneMusic();

        // The answer: this frame leaves for the character select, which asks for no music of its own and
        // hides the credits. The loading screen after it stops only the login theme.
        CurrentProtocolState = RECEIVE_LOG_IN_SUCCESS;
        PlayLogInSceneMusic();

        const std::vector<std::string> expected{MUSIC_MUTHEME, MUSIC_LOGIN_THEME};
        CHECK(music.log.starts == expected);
    }

    namespace
    {
    std::string GetEnvString(const char* name)
    {
        const char* val = std::getenv(name);
        return val != nullptr ? std::string(val) : std::string();
    }

    void SetEnvString(const char* name, const char* value)
    {
#ifdef _WIN32
        _putenv_s(name, value != nullptr ? value : "");
#else
        if (value == nullptr || value[0] == '\0')
        {
            ::unsetenv(name);
        }
        else
        {
            ::setenv(name, value, 1);
        }
#endif
    }

    class ScopedTicketEnv
    {
    public:
        ScopedTicketEnv()
            : m_prevUser(GetEnvString("HNMO_LOGIN_USER")),
              m_prevTicket(GetEnvString("HNMO_LOGIN_TICKET"))
        {
        }

        ~ScopedTicketEnv()
        {
            SetEnvString("HNMO_LOGIN_USER", m_prevUser.c_str());
            SetEnvString("HNMO_LOGIN_TICKET", m_prevTicket.c_str());
        }

        ScopedTicketEnv(const ScopedTicketEnv&) = delete;
        ScopedTicketEnv& operator=(const ScopedTicketEnv&) = delete;

    private:
        std::string m_prevUser;
        std::string m_prevTicket;
    };

    class ScopedJoinState
    {
    public:
        ScopedJoinState()
            : m_socket(SocketClient),
              m_logIn(LogIn),
              m_heroKey(HeroKey),
              m_protocol(CurrentProtocolState)
        {
            std::memcpy(m_logInId, LogInID, sizeof(m_logInId));
            std::memcpy(m_version, Version, sizeof(m_version));
        }

        ~ScopedJoinState()
        {
            SocketClient = m_socket;
            LogIn = m_logIn;
            HeroKey = m_heroKey;
            CurrentProtocolState = m_protocol;
            std::memcpy(LogInID, m_logInId, sizeof(LogInID));
            std::memcpy(Version, m_version, sizeof(Version));
            ReconnectManager::Instance().ClearSession();
            LoginSceneReconnect::Instance().Reset();
        }

        ScopedJoinState(const ScopedJoinState&) = delete;
        ScopedJoinState& operator=(const ScopedJoinState&) = delete;

    private:
        Connection* m_socket = nullptr;
        int m_logIn = 0;
        int m_heroKey = 0;
        int m_protocol = 0;
        wchar_t m_logInId[MAX_USERNAME_SIZE + 1]{};
        BYTE m_version[SIZE_PROTOCOLVERSION]{};
    };

    class LoopbackPeer
    {
    public:
        LoopbackPeer() { Open(); }
        ~LoopbackPeer() { Close(); }
        LoopbackPeer(const LoopbackPeer&) = delete;
        LoopbackPeer& operator=(const LoopbackPeer&) = delete;

        int port = 0;

        void Accept()
        {
            fd_set readable;
            FD_ZERO(&readable);
            FD_SET(m_listener, &readable);
            timeval wait{2, 0};
#ifdef _WIN32
            REQUIRE(select(0, &readable, nullptr, nullptr, &wait) == 1);
            m_peer = accept(m_listener, nullptr, nullptr);
            REQUIRE(m_peer != INVALID_SOCKET);
#else
            REQUIRE(select(m_listener + 1, &readable, nullptr, nullptr, &wait) == 1);
            m_peer = accept(m_listener, nullptr, nullptr);
            REQUIRE(m_peer >= 0);
#endif
        }

        std::vector<BYTE> Collect(int maxWaitMs = 500, bool stopAfterData = false)
        {
            std::vector<BYTE> bytes;
            const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(maxWaitMs);
            auto drainUntil = deadline;
            while (std::chrono::steady_clock::now() < (bytes.empty() ? deadline : drainUntil))
            {
                fd_set readable;
                FD_ZERO(&readable);
                FD_SET(m_peer, &readable);
                timeval wait{0, 10000};
#ifdef _WIN32
                const int ready = select(0, &readable, nullptr, nullptr, &wait);
#else
                const int ready = select(m_peer + 1, &readable, nullptr, nullptr, &wait);
#endif
                if (ready <= 0)
                    continue;
                char buffer[2048];
                const int count = static_cast<int>(recv(m_peer, buffer, sizeof(buffer), 0));
                if (count <= 0)
                    break;
                bytes.insert(bytes.end(), reinterpret_cast<const BYTE*>(buffer),
                             reinterpret_cast<const BYTE*>(buffer) + count);
                if (stopAfterData)
                {
                    drainUntil = std::min(deadline, std::chrono::steady_clock::now() + std::chrono::milliseconds(30));
                }
            }
            return bytes;
        }

    private:
        void Open()
        {
#ifdef _WIN32
            WSADATA data{};
            REQUIRE(WSAStartup(MAKEWORD(2, 2), &data) == 0);
            m_started = true;
            m_listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
            REQUIRE(m_listener != INVALID_SOCKET);
            sockaddr_in address{};
            address.sin_family = AF_INET;
            address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
            REQUIRE(bind(m_listener, reinterpret_cast<sockaddr*>(&address), sizeof(address)) == 0);
            REQUIRE(listen(m_listener, 1) == 0);
            int size = sizeof(address);
            REQUIRE(getsockname(m_listener, reinterpret_cast<sockaddr*>(&address), &size) == 0);
            port = ntohs(address.sin_port);
#else
            m_listener = socket(AF_INET, SOCK_STREAM, 0);
            REQUIRE(m_listener >= 0);
            sockaddr_in address{};
            address.sin_family = AF_INET;
            address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
            REQUIRE(bind(m_listener, reinterpret_cast<sockaddr*>(&address), sizeof(address)) == 0);
            REQUIRE(listen(m_listener, 1) == 0);
            socklen_t size = sizeof(address);
            REQUIRE(getsockname(m_listener, reinterpret_cast<sockaddr*>(&address), &size) == 0);
            port = ntohs(address.sin_port);
#endif
        }

        void Close()
        {
#ifdef _WIN32
            if (m_peer != INVALID_SOCKET) closesocket(m_peer);
            if (m_listener != INVALID_SOCKET) closesocket(m_listener);
            if (m_started) WSACleanup();
#else
            if (m_peer >= 0) close(m_peer);
            if (m_listener >= 0) close(m_listener);
#endif
        }

#ifdef _WIN32
        SOCKET m_listener = INVALID_SOCKET;
        SOCKET m_peer = INVALID_SOCKET;
        bool m_started = false;
#else
        int m_listener = -1;
        int m_peer = -1;
#endif
    };

    PRECEIVE_JOIN_SERVER MakeJoinServerPacket(BYTE result, BYTE numH, BYTE numL, const BYTE* versionBytes)
    {
        PRECEIVE_JOIN_SERVER pkt{};
        pkt.Header.Code = 0xC1;
        pkt.Header.Size = sizeof(pkt);
        pkt.Header.HeadCode = 0xF1;
        pkt.SubCode = 0x00;
        pkt.Result = result;
        pkt.NumberH = numH;
        pkt.NumberL = numL;
        std::memcpy(pkt.Version, versionBytes, SIZE_PROTOCOLVERSION);
        return pkt;
    }
    } // namespace

    TEST_CASE("ReceiveJoinServer greeting sets protocol state and HeroKey before one-time ticket login [network][i265]")
    {
        LoginScreen screen;
        ScopedTicketEnv ticketEnv;
        ScopedJoinState joinState;

        LoadManagedLibrary();
        REQUIRE(hnmo_client_library_handle != nullptr);

        LoopbackPeer peer;
        auto conn = std::make_unique<Connection>(u"127.0.0.1", peer.port, false, nullptr);
        SocketClient = conn.get();
        peer.Accept();

        Version[0] = '1';
        Version[1] = '0';
        Version[2] = '4';
        Version[3] = '0';
        Version[4] = '4';

        // 1. Happy path: greeting MUST set HeroKey & RECEIVE_JOIN_SERVER_SUCCESS BEFORE ShowLoginWindow triggers ticket login.
        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "one-time-secret-999");
        CurrentProtocolState = REQUEST_JOIN_SERVER;
        LogIn = 0;
        HeroKey = 0;

        const auto okJoin = MakeJoinServerPacket(0x01, 0x12, 0x34, Version);
        ReceiveJoinServer(reinterpret_cast<const BYTE*>(&okJoin));

        CHECK(HeroKey == 0x1234);
        CHECK(LogIn == 1);
        CHECK(CurrentProtocolState == REQUEST_LOG_IN);
        CHECK_FALSE(g_LoginWin.IsVisible());
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        const std::vector<BYTE> wire = peer.Collect(1000, true);
        REQUIRE_FALSE(wire.empty());
        const std::string wireText(reinterpret_cast<const char*>(wire.data()), wire.size());
        CHECK(wireText.find("alice") != std::string::npos);
        CHECK(wireText.find("one-time-secret-999") != std::string::npos);

        // 2. Version mismatch MUST clear ticket, keep LogIn == 0, and never transmit the one-time ticket.
        SetEnvString("HNMO_LOGIN_USER", "bob");
        SetEnvString("HNMO_LOGIN_TICKET", "mismatch-ticket-888");
        CurrentProtocolState = REQUEST_JOIN_SERVER;
        LogIn = 0;
        BYTE newerVersion[SIZE_PROTOCOLVERSION] = {'9', '0', '4', '0', '4'};
        const auto badVerJoin = MakeJoinServerPacket(0x01, 0x00, 0x01, newerVersion);
        ReceiveJoinServer(reinterpret_cast<const BYTE*>(&badVerJoin));

        CHECK(LogIn == 0);
        CHECK_FALSE(g_LoginWin.IsVisible());
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());
        CHECK(peer.Collect(200, false).empty());
    }

    TEST_CASE("One-time ticket environment variables are cleared across every failure, cancel, fallback, and teardown path [network][i265]")
    {
        LoginScreen screen;
        ScopedTicketEnv ticketEnv;
        ScopedJoinState joinState;

        // 1. Partial env vars (orphan ticket without user, or user without ticket) must both be wiped.
        CurrentProtocolState = RECEIVE_JOIN_SERVER_SUCCESS;
        SetEnvString("HNMO_LOGIN_TICKET", "orphan-ticket-1");
        SetEnvString("HNMO_LOGIN_USER", "");
        g_LoginWin.Show(true);
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        SetEnvString("HNMO_LOGIN_USER", "orphan-user");
        SetEnvString("HNMO_LOGIN_TICKET", "");
        g_LoginWin.Show(true);
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        // 2. ReceiveJoinServer non-success Result clears both env vars.
        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "fail-join-ticket");
        CurrentProtocolState = REQUEST_JOIN_SERVER;
        const auto errJoin = MakeJoinServerPacket(0x00, 0x00, 0x00, Version);
        ReceiveJoinServer(reinterpret_cast<const BYTE*>(&errJoin));
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        // 3. GameServer login rejection (0xF1 0x01 non-success values) clears both env vars.
        LoadManagedLibrary();
        REQUIRE(hnmo_client_library_handle != nullptr);
        LoopbackPeer peer;
        auto conn = std::make_unique<Connection>(u"127.0.0.1", peer.port, false, nullptr);
        SocketClient = conn.get();
        peer.Accept();

        for (const BYTE failCode : {BYTE{0x00}, BYTE{0x02}, BYTE{0x05}, BYTE{0x06}, BYTE{0x08}})
        {
            CAPTURE(failCode);
            SetEnvString("HNMO_LOGIN_USER", "alice");
            SetEnvString("HNMO_LOGIN_TICKET", "reject-ticket");

            PacketInfo pkt{};
            pkt.ConnectionHandle = conn->GetId();
            pkt.Size = 5;
            pkt.ReceiveBuffer = std::make_unique<std::uint8_t[]>(5);
            pkt.ReceiveBuffer[0] = 0xC1;
            pkt.ReceiveBuffer[1] = 0x05;
            pkt.ReceiveBuffer[2] = 0xF1;
            pkt.ReceiveBuffer[3] = 0x01;
            pkt.ReceiveBuffer[4] = failCode;
            ProcessPacketCallback(&pkt);

            CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
            CHECK(GetEnvString("HNMO_LOGIN_USER").empty());
        }

        // 4. Manual login button attempt clears leftover ticket env vars.
        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "manual-login-leftover");
        CurrentProtocolState = RECEIVE_JOIN_SERVER_SUCCESS;
        g_LoginWin.RmlClickOk();
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        // 5. MsgWin OK dismissal of a login failure clears ticket env vars before re-showing login window.
        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "msgwin-leftover");
        CurrentProtocolState = REQUEST_LOG_IN;
        g_MsgWin.PopUp(RECEIVE_LOG_IN_FAIL_PASSWORD);
        CHECK(g_MsgWin.DismissMessage());
        CHECK(CurrentProtocolState == RECEIVE_JOIN_SERVER_SUCCESS);
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        // 6. Reconnect lifecycle transitions clear ticket env vars.
        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "reconnect-begin-ticket");
        ReconnectManager::Instance().RequestBegin();
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "reconnect-clear-ticket");
        ReconnectManager::Instance().ClearSession();
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        // 7. Null SocketClient, manual SubmitCredentials, and CancelLogin must wipe tickets cleanly.
        SocketClient = nullptr;
        CurrentProtocolState = RECEIVE_JOIN_SERVER_SUCCESS;
        LogIn = 0;
        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "null-socket-ticket");
        g_LoginWin.Show(true);
        CHECK(LogIn == 0);
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "submit-creds-ticket");
        CurrentProtocolState = RECEIVE_JOIN_SERVER_SUCCESS;
        g_LoginWin.SubmitCredentials(L"alice", L"secret");
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());

        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "cancel-login-ticket");
        g_LoginWin.RmlClickCancel();
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());
    }

    TEST_CASE("Same-realm click and quiet reconnect failure preserve one-time ticket [network][i265]")
    {
        LoginScreen screen;
        using GameLogic::SeasonNine::RealmKey;
        using GameLogic::SeasonNine::RealmSessionCache;
        RealmSessionCache::Instance().ClearAll();
        REQUIRE(RealmSessionCache::Instance().ActiveRealm() == RealmKey::SeasonSix);

        // 1. Clicking the already-active realm tab must NOT wipe HNMO_LOGIN_TICKET or reconnect.
        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "same-realm-ticket");
        g_ServerSelWin.RmlClickSelectRealm("s6");
        CHECK(g_ServerSelWin.SwitchRealmByKey("s6"));
        g_ServerSelWin.Update();
        CHECK(GetEnvString("HNMO_LOGIN_TICKET") == "same-realm-ticket");
        CHECK(GetEnvString("HNMO_LOGIN_USER") == "alice");

        // 2. Quiet background reconnect failure (m_quiet == true) preserves the one-time ticket,
        //    whereas a visible interactive reconnect failure (!m_quiet) still clears it.
        class StubLink : public LoginSceneReconnectLink
        {
        public:
            bool connected = false;
            LoginServer server = LoginServer::Connect;
            int connectionId = 1;
            double now = 1000.0;

            bool IsConnected() const override { return connected; }
            LoginServer ConnectedServer() const override { return server; }
            int ConnectionId() const override { return connectionId; }
            std::optional<LoginServer> AwaitedServer() const override { return std::nullopt; }
            bool IsServerListShown() const override { return true; }
            bool Connect(LoginServer s) override
            {
                server = s;
                connected = false;
                ++connectionId;
                return true;
            }
            void SendServerListRequest() override {}
            void ShowConnecting() override {}
            void ShowFailure() override {}
            bool IsFailureShown() const override { return false; }
            void HideFailure() override {}
            double NowMs() const override { return now; }
        };

        StubLink stub;
        stub.connected = true;
        LoginSceneReconnect reconnect(stub);
        reconnect.OnGreeting(LoginServer::Connect);
        for (int refresh = 1; refresh < 20; ++refresh)
        {
            stub.now += 30000.0;
            reconnect.Update();
        }
        // Exhausting the per-connection list limit triggers a quiet background renewal (m_quiet = true).
        stub.now += 30000.0;
        reconnect.Update();
        REQUIRE(reconnect.IsReconnecting());

        SetEnvString("HNMO_LOGIN_USER", "alice");
        SetEnvString("HNMO_LOGIN_TICKET", "quiet-reconnect-ticket");
        reconnect.OnConnectionLost();
        CHECK_FALSE(reconnect.IsReconnecting());
        CHECK(GetEnvString("HNMO_LOGIN_TICKET") == "quiet-reconnect-ticket");
        CHECK(GetEnvString("HNMO_LOGIN_USER") == "alice");

        // Visible interactive failure (!m_quiet) still clears the stale ticket.
        CHECK_FALSE(reconnect.EnsureConnected(LoginServer::Connect, [] {}));
        reconnect.OnConnectionLost();
        CHECK(GetEnvString("HNMO_LOGIN_TICKET").empty());
        CHECK(GetEnvString("HNMO_LOGIN_USER").empty());
    }

    TEST_CASE("Server select Show offloads launcher-info fetch from UI thread [network][u4]")
    {
        LoginScreen screen;

        class LocalHttpMetadataServer
        {
        public:
            int port = 0;
            std::atomic<bool> launcherInfoRequested{false};
            std::atomic<bool> ready{false};

            LocalHttpMetadataServer()
            {
#ifdef _WIN32
                WSADATA data{};
                if (WSAStartup(MAKEWORD(2, 2), &data) != 0)
                    return;
                m_wsaStarted = true;
                m_listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
                if (m_listener == INVALID_SOCKET)
                    return;
                sockaddr_in addr{};
                addr.sin_family = AF_INET;
                addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
                if (bind(m_listener, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0 ||
                    listen(m_listener, 8) != 0)
                    return;
                int len = sizeof(addr);
                if (getsockname(m_listener, reinterpret_cast<sockaddr*>(&addr), &len) != 0)
                    return;
#else
                m_listener = socket(AF_INET, SOCK_STREAM, 0);
                if (m_listener < 0)
                    return;
                sockaddr_in addr{};
                addr.sin_family = AF_INET;
                addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
                if (bind(m_listener, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0 ||
                    listen(m_listener, 8) != 0)
                    return;
                socklen_t len = sizeof(addr);
                if (getsockname(m_listener, reinterpret_cast<sockaddr*>(&addr), &len) != 0)
                    return;
#endif
                port = ntohs(addr.sin_port);
                ready.store(true);
                m_thread = std::thread([this] { Serve(); });
            }

            ~LocalHttpMetadataServer()
            {
                m_stop.store(true);
#ifdef _WIN32
                if (m_listener != INVALID_SOCKET)
                {
                    closesocket(m_listener);
                    m_listener = INVALID_SOCKET;
                }
                if (m_thread.joinable())
                    m_thread.join();
                for (auto& clientThread : m_clientThreads)
                {
                    if (clientThread.joinable())
                        clientThread.join();
                }
                if (m_wsaStarted)
                    WSACleanup();
#else
                if (m_listener >= 0)
                {
                    close(m_listener);
                    m_listener = -1;
                }
                if (m_thread.joinable())
                    m_thread.join();
                for (auto& clientThread : m_clientThreads)
                {
                    if (clientThread.joinable())
                        clientThread.join();
                }
#endif
            }

        private:
#ifdef _WIN32
            void HandleClient(SOCKET client)
#else
            void HandleClient(int client)
#endif
            {
                char buf[2048]{};
                const int n = static_cast<int>(recv(client, buf, sizeof(buf) - 1, 0));
                const std::string req = n > 0 ? std::string(buf, static_cast<std::size_t>(n)) : std::string();

                std::string body = "{}";
                if (req.find("/data/seasons.json") != std::string::npos)
                {
                    body = R"({"s6":true,"s9":false,"connect":{"s6":44406,"s9":null,"arena":null}})";
                }
                else if (req.find("/website/data") != std::string::npos)
                {
                    body = R"({"updatedAt":"2026-12-02T00:00:00Z","worlds":[{"worldId":"s6-1","season":"s6","seasonBadge":"S6","nameEn":"Lorencia","nameVi":"Lorencia","isRunning":true,"isOpen":true,"experienceMultiplier":10.0,"totalPlayers":5,"totalCapacity":100,"servers":[{"id":0,"isRunning":true}]}],"servers":[{"id":0,"players":5,"capacity":100,"isRunning":true,"experienceRate":10,"masterExperienceRate":5,"maximumLevel":400,"maximumMasterLevel":200,"maximumPartySize":5,"maximumCharactersPerAccount":5}]})";
                }
                else if (req.find("/api/website/launcher-info") != std::string::npos)
                {
                    launcherInfoRequested.store(true);
                    for (int i = 0; i < 35 && !m_stop.load(); ++i)
                        std::this_thread::sleep_for(std::chrono::milliseconds(10));
                    body = R"({"name":"Async Realm","status":"online"})";
                }

                const std::string reply =
                    "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " +
                    std::to_string(body.size()) + "\r\n\r\n" + body;
                send(client, reply.data(), static_cast<int>(reply.size()), 0);
#ifdef _WIN32
                closesocket(client);
#else
                close(client);
#endif
            }

            void Serve()
            {
                while (!m_stop.load())
                {
                    fd_set readable;
                    FD_ZERO(&readable);
                    FD_SET(m_listener, &readable);
                    timeval wait{0, 20000};
#ifdef _WIN32
                    const int sel = select(0, &readable, nullptr, nullptr, &wait);
                    if (sel <= 0)
                        continue;
                    SOCKET client = accept(m_listener, nullptr, nullptr);
                    if (client == INVALID_SOCKET)
                        continue;
#else
                    const int sel = select(m_listener + 1, &readable, nullptr, nullptr, &wait);
                    if (sel <= 0)
                        continue;
                    int client = accept(m_listener, nullptr, nullptr);
                    if (client < 0)
                        continue;
#endif
                    m_clientThreads.emplace_back([this, client] { HandleClient(client); });
                }
            }

            std::atomic<bool> m_stop{false};
            std::thread m_thread;
            std::vector<std::thread> m_clientThreads;
#ifdef _WIN32
            bool m_wsaStarted = false;
            SOCKET m_listener = INVALID_SOCKET;
#else
            int m_listener = -1;
#endif
        } server;

        REQUIRE(server.ready.load());

        struct ScopedMetadataTestEnv
        {
            std::filesystem::path configPath = GameConfig::GetInstance().GetConfigPath();
            bool hadConfig = false;
            bool hadParent = false;
            std::string prevConfig;
            const wchar_t* prevIp = szServerIpAddress;

            explicit ScopedMetadataTestEnv(int testPort)
            {
                std::error_code ec;
                const std::filesystem::path parent = configPath.parent_path();
                hadParent = parent.empty() || std::filesystem::exists(parent, ec);
                if (std::filesystem::exists(configPath, ec))
                {
                    hadConfig = true;
                    std::ifstream in(configPath, std::ios::binary);
                    prevConfig.assign(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
                }
                if (!parent.empty())
                {
                    std::filesystem::create_directories(parent, ec);
                }
                std::ofstream out(configPath, std::ios::binary | std::ios::trunc);
                out << "[CONNECTION SETTINGS]\r\nWebScheme=http\r\nLocalWebHttp=1\r\nWebPort=" << testPort << "\r\n";
                out.close();
                GameConfig::GetInstance().Load();
                szServerIpAddress = L"127.0.0.1";
                GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
            }

            ~ScopedMetadataTestEnv()
            {
                g_ServerSelWin.Release();
                g_ServerSelWin.ShutdownLauncherInfoFetch();
                GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
                szServerIpAddress = prevIp;
                if (hadConfig)
                {
                    std::error_code ec;
                    if (!configPath.parent_path().empty())
                    {
                        std::filesystem::create_directories(configPath.parent_path(), ec);
                    }
                    std::ofstream out(configPath, std::ios::binary | std::ios::trunc);
                    out.write(prevConfig.data(), static_cast<std::streamsize>(prevConfig.size()));
                }
                else
                {
                    std::error_code ec;
                    std::filesystem::remove(configPath, ec);
                    if (!hadParent && !configPath.parent_path().empty())
                    {
                        std::filesystem::remove(configPath.parent_path(), ec);
                    }
                }
                GameConfig::GetInstance().Load();
            }
        } env(server.port);

        const auto t0 = std::chrono::steady_clock::now();
        g_ServerSelWin.Show(true);
        const auto elapsedMs =
            std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now() - t0).count();

        CHECK(elapsedMs < 150);
        for (int i = 0; i < 40 && !server.launcherInfoRequested.load(); ++i)
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        CHECK(server.launcherInfoRequested.load());
        g_ServerSelWin.Release();
        g_ServerSelWin.ShutdownLauncherInfoFetch();
    }

    TEST_CASE("Server select async launcher-info applies resolved title and cancels cleanly on release or destroy [network][u4]")
    {
        LoginScreen screen;

        class LocalSeasonsOnlyServer
        {
        public:
            int port = 0;
            std::atomic<bool> ready{false};

            LocalSeasonsOnlyServer()
            {
#ifdef _WIN32
                WSADATA data{};
                if (WSAStartup(MAKEWORD(2, 2), &data) != 0)
                    return;
                m_wsaStarted = true;
                m_listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
                if (m_listener == INVALID_SOCKET)
                    return;
                sockaddr_in addr{};
                addr.sin_family = AF_INET;
                addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
                if (bind(m_listener, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0 ||
                    listen(m_listener, 8) != 0)
                    return;
                int len = sizeof(addr);
                if (getsockname(m_listener, reinterpret_cast<sockaddr*>(&addr), &len) != 0)
                    return;
#else
                m_listener = socket(AF_INET, SOCK_STREAM, 0);
                if (m_listener < 0)
                    return;
                sockaddr_in addr{};
                addr.sin_family = AF_INET;
                addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
                if (bind(m_listener, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0 ||
                    listen(m_listener, 8) != 0)
                    return;
                socklen_t len = sizeof(addr);
                if (getsockname(m_listener, reinterpret_cast<sockaddr*>(&addr), &len) != 0)
                    return;
#endif
                port = ntohs(addr.sin_port);
                ready.store(true);
                m_thread = std::thread([this] { Serve(); });
            }

            ~LocalSeasonsOnlyServer()
            {
                m_stop.store(true);
#ifdef _WIN32
                if (m_listener != INVALID_SOCKET)
                {
                    closesocket(m_listener);
                    m_listener = INVALID_SOCKET;
                }
                if (m_thread.joinable())
                    m_thread.join();
                if (m_wsaStarted)
                    WSACleanup();
#else
                if (m_listener >= 0)
                {
                    close(m_listener);
                    m_listener = -1;
                }
                if (m_thread.joinable())
                    m_thread.join();
#endif
            }

        private:
            void Serve()
            {
                while (!m_stop.load())
                {
                    fd_set readable;
                    FD_ZERO(&readable);
                    FD_SET(m_listener, &readable);
                    timeval wait{0, 20000};
#ifdef _WIN32
                    if (select(0, &readable, nullptr, nullptr, &wait) <= 0)
                        continue;
                    SOCKET client = accept(m_listener, nullptr, nullptr);
                    if (client == INVALID_SOCKET)
                        continue;
#else
                    if (select(m_listener + 1, &readable, nullptr, nullptr, &wait) <= 0)
                        continue;
                    int client = accept(m_listener, nullptr, nullptr);
                    if (client < 0)
                        continue;
#endif
                    char buf[2048]{};
                    const int n = static_cast<int>(recv(client, buf, sizeof(buf) - 1, 0));
                    const std::string req = n > 0 ? std::string(buf, static_cast<std::size_t>(n)) : std::string();
                    std::string body = "{}";
                    if (req.find("/data/seasons.json") != std::string::npos)
                        body = R"({"s6":true,"s9":false,"connect":{"s6":44406,"s9":null,"arena":null}})";
                    else if (req.find("/website/data") != std::string::npos)
                        body = R"({"updatedAt":"2026-12-02T00:00:00Z","worlds":[{"worldId":"s6-1","season":"s6","seasonBadge":"S6","nameEn":"Lorencia","nameVi":"Lorencia","isRunning":true,"isOpen":true,"experienceMultiplier":10.0,"totalPlayers":5,"totalCapacity":100,"servers":[{"id":0,"isRunning":true}]}],"servers":[{"id":0,"players":5,"capacity":100,"isRunning":true,"experienceRate":10,"masterExperienceRate":5,"maximumLevel":400,"maximumMasterLevel":200,"maximumPartySize":5,"maximumCharactersPerAccount":5}]})";
                    const std::string reply =
                        "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " +
                        std::to_string(body.size()) + "\r\n\r\n" + body;
                    send(client, reply.data(), static_cast<int>(reply.size()), 0);
#ifdef _WIN32
                    closesocket(client);
#else
                    close(client);
#endif
                }
            }

            std::atomic<bool> m_stop{false};
            std::thread m_thread;
#ifdef _WIN32
            bool m_wsaStarted = false;
            SOCKET m_listener = INVALID_SOCKET;
#else
            int m_listener = -1;
#endif
        } server;

        REQUIRE(server.ready.load());

        struct ScopedMetadataTestEnv
        {
            std::filesystem::path configPath = GameConfig::GetInstance().GetConfigPath();
            bool hadConfig = false;
            bool hadParent = false;
            std::string prevConfig;
            const wchar_t* prevIp = szServerIpAddress;

            explicit ScopedMetadataTestEnv(int testPort)
            {
                std::error_code ec;
                const std::filesystem::path parent = configPath.parent_path();
                hadParent = parent.empty() || std::filesystem::exists(parent, ec);
                if (std::filesystem::exists(configPath, ec))
                {
                    hadConfig = true;
                    std::ifstream in(configPath, std::ios::binary);
                    prevConfig.assign(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
                }
                if (!parent.empty())
                {
                    std::filesystem::create_directories(parent, ec);
                }
                std::ofstream out(configPath, std::ios::binary | std::ios::trunc);
                out << "[CONNECTION SETTINGS]\r\nWebScheme=http\r\nLocalWebHttp=1\r\nWebPort=" << testPort << "\r\n";
                out.close();
                GameConfig::GetInstance().Load();
                szServerIpAddress = L"127.0.0.1";
                GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
            }

            ~ScopedMetadataTestEnv()
            {
                GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
                szServerIpAddress = prevIp;
                if (hadConfig)
                {
                    std::error_code ec;
                    if (!configPath.parent_path().empty())
                    {
                        std::filesystem::create_directories(configPath.parent_path(), ec);
                    }
                    std::ofstream out(configPath, std::ios::binary | std::ios::trunc);
                    out.write(prevConfig.data(), static_cast<std::streamsize>(prevConfig.size()));
                }
                else
                {
                    std::error_code ec;
                    std::filesystem::remove(configPath, ec);
                    if (!hadParent && !configPath.parent_path().empty())
                    {
                        std::filesystem::remove(configPath.parent_path(), ec);
                    }
                }
                GameConfig::GetInstance().Load();
            }
        } env(server.port);

        auto fetchStarted = std::make_shared<std::atomic<bool>>(false);
        auto allowFinish = std::make_shared<std::atomic<bool>>(false);
        auto fetchFinished = std::make_shared<std::atomic<bool>>(false);
        std::vector<std::string> appliedTitles;

        auto makeMockFetcher = [](std::shared_ptr<std::atomic<bool>> started,
                                  std::shared_ptr<std::atomic<bool>> allow,
                                  std::shared_ptr<std::atomic<bool>> done,
                                  std::string jsonBody)
        {
            return [started, allow, done, jsonBody = std::move(jsonBody)](const std::string&, long) -> GameLogic::SeasonNine::HttpFetchResult
            {
                started->store(true);
                for (int i = 0; i < 100 && !allow->load(); ++i)
                    std::this_thread::sleep_for(std::chrono::milliseconds(5));
                done->store(true);
                return {true, 200, GameLogic::SeasonNine::RealmFailureKind::None, jsonBody};
            };
        };

        auto win = std::make_unique<CServerSelWin>();
        win->SetLauncherInfoHooksForTesting(
            makeMockFetcher(fetchStarted, allowFinish, fetchFinished, R"({"name":"M\u00e1y ch\u1ee7 Vi\u1ec7t","status":"online"})"),
            [&appliedTitles](std::string_view title) { appliedTitles.emplace_back(title); });

        // 1. Happy async path: Show(true) returns immediately; polling Update() applies title once fetch completes.
        const auto t0 = std::chrono::steady_clock::now();
        win->Show(true);
        CHECK(std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now() - t0).count() < 150);
        CHECK(appliedTitles.empty());
        allowFinish->store(true);
        for (int i = 0; i < 200 && appliedTitles.empty(); ++i)
        {
            win->Update();
            if (appliedTitles.empty())
                std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
        REQUIRE(fetchFinished->load());
        REQUIRE(appliedTitles.size() == 1);
        CHECK(appliedTitles[0] == "M\xC3\xA1y ch\xE1\xBB\xA7 Vi\xE1\xBB\x87t");

        // 2. Release while fetch is blocked cancels without blocking UI thread and discards late result.
        fetchStarted->store(false);
        allowFinish->store(false);
        fetchFinished->store(false);
        appliedTitles.clear();
        GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
        win->SetLauncherInfoHooksForTesting(
            makeMockFetcher(fetchStarted, allowFinish, fetchFinished, R"({"name":"Stale After Release","status":"online"})"),
            [&appliedTitles](std::string_view title) { appliedTitles.emplace_back(title); });
        win->Show(true);
        for (int i = 0; i < 100 && !fetchStarted->load(); ++i)
            std::this_thread::sleep_for(std::chrono::milliseconds(2));
        REQUIRE(fetchStarted->load());
        const auto tRelease = std::chrono::steady_clock::now();
        win->Release();
        CHECK(std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now() - tRelease).count() < 100);
        allowFinish->store(true);
        for (int i = 0; i < 100 && !fetchFinished->load(); ++i)
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        for (int i = 0; i < 10; ++i)
            win->Update();
        CHECK(appliedTitles.empty());

        // 3. Destroying CServerSelWin mid-fetch joins cleanly when worker unblocks within bounded wait.
        fetchStarted->store(false);
        allowFinish->store(false);
        fetchFinished->store(false);
        GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
        win->Show(true);
        for (int i = 0; i < 100 && !fetchStarted->load(); ++i)
            std::this_thread::sleep_for(std::chrono::milliseconds(2));
        REQUIRE(fetchStarted->load());
        std::thread releaser([allowFinish]() {
            std::this_thread::sleep_for(std::chrono::milliseconds(15));
            allowFinish->store(true);
        });
        win.reset();
        releaser.join();
        CHECK(fetchFinished->load());
        CHECK(appliedTitles.empty());

        // 4. Destroying CServerSelWin while a worker stays blocked past bounded wait detaches safely without deadlock or UAF.
        auto stuckWin = std::make_unique<CServerSelWin>();
        fetchStarted->store(false);
        allowFinish->store(false);
        fetchFinished->store(false);
        stuckWin->SetLauncherInfoHooksForTesting(
            makeMockFetcher(fetchStarted, allowFinish, fetchFinished, R"({"name":"Detached Stale","status":"online"})"),
            [&appliedTitles](std::string_view title) { appliedTitles.emplace_back(title); });
        GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
        stuckWin->Show(true);
        for (int i = 0; i < 100 && !fetchStarted->load(); ++i)
            std::this_thread::sleep_for(std::chrono::milliseconds(2));
        REQUIRE(fetchStarted->load());
        const auto tDestroy = std::chrono::steady_clock::now();
        stuckWin.reset();
        CHECK(std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now() - tDestroy).count() < 500);
        allowFinish->store(true);
        for (int i = 0; i < 200 && !fetchFinished->load(); ++i)
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        CHECK(fetchFinished->load());
        CHECK(appliedTitles.empty());
    }
}
