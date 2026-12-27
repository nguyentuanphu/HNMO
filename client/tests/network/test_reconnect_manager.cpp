// doctest unit tests for the in-game reconnect after the world is gone: ReconnectManager itself, over real connections
// to a game server that the test plays on the loopback interface. The clock is the test's (WorldTime), and the parts of
// the main loop the reconnect works with run in their order: packets, Begin, the login scene's creation, Update.
//
// Run: ctest --test-dir <build directory> --build-config Release -R "\[reconnect\]"

#include "stdafx.h"

#include "doctest.h"

#include "Core/Globals/_enum.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Data/GameConfig/GameConfig.h"
#include "Data/Translation/MultiLanguage.h"
#include "Dotnet/Connection.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzOpenData.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "I18N/All.h"
#include "MUHelper/MuHelper.h"
#include "Network/IncomingPacketQueue.h"
#include "Network/Reconnect/LoginSceneReconnect.h"
#include "Network/Reconnect/ReconnectManager.h"
#include "Network/Server/CSMapServer.h"
#include "Network/Server/WSclient.h"
#include "Render/Models/ZzzBMD.h"
#include "Render/Sprites/GpuUploadSkip.h"
#include "Render/Textures/TextureFailure.h"
#include "Render/Textures/ZzzTexture.h"
#include "Scenes/SceneCommon.h"
#include "Scenes/SceneCore.h"
#include "UI/Core/SceneUICoordinator.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Windows/LoginSceneUpdates.h"
#include "UI/Windows/MsgWin.h"

#include <array>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <functional>
#include <memory>
#include <string>
#include <string_view>
#include <thread>
#include <vector>

#ifdef _WIN32
#include <winsock2.h>
#else
#include <arpa/inet.h>
#include <netinet/in.h>
#include <sys/select.h>
#include <sys/socket.h>
#include <unistd.h>
#endif

extern double WorldTime;
extern int LogIn;
extern BYTE Version[SIZE_PROTOCOLVERSION];
extern BOOL g_bGameServerConnected;

namespace
{
using Phase = ReconnectManager::Phase;

constexpr double LoginTimeoutMs = 10000.0; // ReconnectManager.cpp
constexpr double RetryIntervalMs = 5000.0; // ReconnectManager.cpp
constexpr double FrameMs = 16.0;
constexpr double SettledMs = 30000.0; // ReconnectManager.cpp
constexpr auto NetworkLimit = std::chrono::seconds(20); // for what must come, also on a busy computer
constexpr auto QuietTime = std::chrono::seconds(3);     // for what must not come
constexpr BYTE AlreadyConnected = 0x03;
constexpr BYTE ServerFull = 0x04;
constexpr BYTE ServerBusy = 0x07;
constexpr BYTE TemporarilyBlocked = 0x0E;

#ifdef _WIN32
using Socket = SOCKET;
constexpr Socket NoSocket = INVALID_SOCKET;
void CloseSocketHandle(Socket socket)
{
    closesocket(socket);
}
#else
using Socket = int;
constexpr Socket NoSocket = -1;
void CloseSocketHandle(Socket socket)
{
    close(socket);
}
#endif

// The game server's end: one client at a time, and only what the test tells it to answer.
class GameServer
{
public:
    GameServer()
    {
#ifdef _WIN32
        WSADATA data{};
        REQUIRE(WSAStartup(MAKEWORD(2, 2), &data) == 0);
#endif
        m_listener = socket(AF_INET, SOCK_STREAM, 0);
        REQUIRE(m_listener != NoSocket);
        sockaddr_in address{};
        address.sin_family = AF_INET;
        address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        REQUIRE(bind(m_listener, reinterpret_cast<sockaddr*>(&address), sizeof(address)) == 0);
        REQUIRE(listen(m_listener, 4) == 0);
#ifdef _WIN32
        int size = sizeof(address);
#else
        socklen_t size = sizeof(address);
#endif
        REQUIRE(getsockname(m_listener, reinterpret_cast<sockaddr*>(&address), &size) == 0);
        port = ntohs(address.sin_port);
    }
    ~GameServer()
    {
        CloseClient();
        CloseSocketHandle(m_listener);
#ifdef _WIN32
        WSACleanup();
#endif
    }
    GameServer(const GameServer&) = delete;
    GameServer& operator=(const GameServer&) = delete;

    unsigned short port = 0;

    bool TakesClient()
    {
        if (!IsReadable(m_listener))
        {
            return false;
        }
        CloseClient();
        m_client = accept(m_listener, nullptr, nullptr);
        return m_client != NoSocket;
    }

    // Whether the client sent something (over this connection that is only its login).
    bool DrainIncoming()
    {
        bool any = false;
        while (m_client != NoSocket && IsReadable(m_client))
        {
            char bytes[2048];
            const int n = recv(m_client, bytes, sizeof(bytes), 0);
            if (n <= 0)
            {
                break;
            }
            const auto* raw = reinterpret_cast<const BYTE*>(bytes);
            m_received.insert(m_received.end(), raw, raw + n);
            any = true;
        }
        return any;
    }

    bool HasRequest()
    {
        return DrainIncoming();
    }

    size_t CountAccountLanguagePackets(std::string_view lang)
    {
        DrainIncoming();
        static constexpr std::array<BYTE, 32> kXor32Key{
            0xAB, 0x11, 0xCD, 0xFE, 0x18, 0x23, 0xC5, 0xA3,
            0xCA, 0x33, 0xC1, 0xCC, 0x66, 0x67, 0x21, 0xF3,
            0x32, 0x12, 0x15, 0x35, 0x29, 0xFF, 0xFE, 0x1D,
            0x44, 0xEF, 0xCD, 0x41, 0x26, 0x3C, 0x4E, 0x4D,
        };
        std::array<BYTE, 12> expected{0xC1, 0x0C, 0xF5, 0x70};
        for (size_t i = 0; i < lang.size() && i < 8; ++i)
        {
            expected[4 + i] = static_cast<BYTE>(lang[i]);
        }
        // ConnectionManager wraps encrypted GameServer links in PipelinedXor32Encryptor (headerSize=2).
        for (size_t i = 3; i < expected.size(); ++i)
        {
            expected[i] = static_cast<BYTE>(expected[i] ^ expected[i - 1] ^ kXor32Key[i % 32]);
        }
        size_t count = 0;
        size_t pos = 0;
        while (pos + 2 <= m_received.size())
        {
            const BYTE prefix = m_received[pos];
            size_t packetSize = 0;
            if (prefix == 0xC1 || prefix == 0xC3)
            {
                packetSize = m_received[pos + 1];
            }
            else if ((prefix == 0xC2 || prefix == 0xC4) && pos + 3 <= m_received.size())
            {
                packetSize = (static_cast<size_t>(m_received[pos + 1]) << 8) | m_received[pos + 2];
            }
            if (packetSize < 2 || pos + packetSize > m_received.size())
            {
                break;
            }
            if (packetSize == expected.size() && std::memcmp(m_received.data() + pos, expected.data(), expected.size()) == 0)
            {
                ++count;
            }
            pos += packetSize;
        }
        return count;
    }

    void ClearReceived()
    {
        DrainIncoming();
        m_received.clear();
    }

    void SendLogOutToCharSelect()
    {
        const BYTE packet[] = {0xC1, 0x05, 0xF1, 0x02, 0x01};
        Send(packet, sizeof(packet));
    }

    // `newer`: how many versions the server is ahead of this client.
    void Greet(BYTE newer = 0)
    {
        PRECEIVE_JOIN_SERVER greeting{};
        greeting.Header.Code = 0xC1;
        greeting.Header.Size = sizeof(greeting);
        greeting.Header.HeadCode = 0xF1;
        greeting.Result = 0x01;
        std::memcpy(greeting.Version, Version, SIZE_PROTOCOLVERSION);
        greeting.Version[SIZE_PROTOCOLVERSION - 1] += newer;
        Send(&greeting, sizeof(greeting));
    }

    void AnswerLogin(BYTE result)
    {
        const BYTE answer[] = {0xC1, 0x05, 0xF1, 0x01, result};
        Send(answer, sizeof(answer));
    }

    void Kick()
    {
        const BYTE notice[] = {0xC1, 0x04, 0xF5, 0x2B};
        Send(notice, sizeof(notice));
    }

    // Ends the connection behind what was sent, as a server does. Closing the socket instead resets the connection while
    // a request of the client is still unread, and what was sent last can be lost with it.
    void HangUp()
    {
#ifdef _WIN32
        REQUIRE(shutdown(m_client, SD_SEND) == 0);
#else
        REQUIRE(shutdown(m_client, SHUT_WR) == 0);
#endif
    }

    void CloseClient()
    {
        if (m_client != NoSocket)
        {
            CloseSocketHandle(m_client);
            m_client = NoSocket;
        }
    }

private:
    static bool IsReadable(Socket socket)
    {
        fd_set readable;
        FD_ZERO(&readable);
        FD_SET(socket, &readable);
        timeval noWait{0, 0};
        return select(static_cast<int>(socket) + 1, &readable, nullptr, nullptr, &noWait) == 1;
    }

    void Send(const void* bytes, int size)
    {
        REQUIRE(send(m_client, static_cast<const char*>(bytes), size, 0) == size);
    }

    Socket m_listener = NoSocket;
    Socket m_client = NoSocket;
    std::vector<BYTE> m_received;
};

// What the teardown to the login screen clears, allocated as the client does at its start.
class ClientObjects
{
public:
    ClientObjects()
    {
        CharactersClient = m_characters.get();
        Hero = m_characters.get();
        CharacterMachine = m_machine.get();
        CharacterAttribute = &m_machine->Character;
        Models = m_models.get();
    }
    ~ClientObjects()
    {
        CharactersClient = m_previousCharacters;
        Hero = m_previousHero;
        CharacterMachine = m_previousMachine;
        CharacterAttribute = m_previousAttribute;
        Models = m_previousModels;
    }
    ClientObjects(const ClientObjects&) = delete;
    ClientObjects& operator=(const ClientObjects&) = delete;

private:
    std::unique_ptr<CHARACTER[]> m_characters = std::make_unique<CHARACTER[]>(MAX_CHARACTERS_CLIENT + 1);
    std::unique_ptr<CHARACTER_MACHINE> m_machine = std::make_unique<CHARACTER_MACHINE>();
    std::unique_ptr<BMD[]> m_models = std::make_unique<BMD[]>(MAX_MODELS + 1024);
    CHARACTER* m_previousCharacters = CharactersClient;
    CHARACTER* m_previousHero = Hero;
    CHARACTER_MACHINE* m_previousMachine = CharacterMachine;
    CHARACTER_ATTRIBUTE* m_previousAttribute = CharacterAttribute;
    BMD* m_previousModels = Models;
};

// The game's windows, which the teardown resets; they stay for the whole test run, as in the client. Nothing is drawn.
void CreateGameWindows()
{
    std::filesystem::current_path(MU_BIN_DIR);
    g_strSelectedML = L"Eng";
    static CMultiLanguage s_multiLanguage(g_strSelectedML);
    Render::Sprites::SetGpuUploadsSkipped(true);
    Render::Textures::SetTextureErrorCollector([](const std::string&) {});
    static const bool isCreated = LoadBitmap(L"Interface\\message_back.tga", BITMAP_MESSAGE_WIN) &&
                                  g_pNewUISystem->Create() && g_pNewUISystem->LoadMainSceneInterface();
    REQUIRE(isCreated);
    // As the client's end does (DestroyWindow() in Winmain.cpp): the windows go while the log is still there. Releasing
    // their images writes to it, and the program's end destroys what was made last first.
    static const bool isReleasedAtExit = []
    {
        mu::log::Get("render");
        return std::atexit([] { g_pNewUISystem->Release(); }) == 0;
    }();
    REQUIRE(isReleasedAtExit);
}

std::wstring WithoutSpaces(std::wstring text)
{
    std::erase(text, L' ');
    return text;
}

// Whether the message box shows `text`, which it may have broken into two lines.
bool MessageReads(const wchar_t* text)
{
    return WithoutSpaces(std::wstring(g_MsgWin.MessageLine(0)) + g_MsgWin.MessageLine(1)) == WithoutSpaces(text);
}

// A client that played on `server` and lost the connection. It stands on the character list instead of in the world:
// the teardown is the same but for the world's own data, which a test has none of.
class LostClient
{
public:
    LostClient()
    {
        LoadManagedLibrary();
        REQUIRE(hnmo_client_library_handle != nullptr);
        CreateGameWindows();

        auto& realms = GameLogic::SeasonNine::RealmSessionCache::Instance();
        realms.ClearAll();
        WorldTime = 1000000.0;
        SceneFlag = CHARACTER_SCENE;
        InitLogIn = false;
        manager.CacheServer(L"127.0.0.1", server.port, realms.Generation());
        manager.CacheCredentials(L"player", L"secret");
        manager.CacheCharacter(L"Hero");
        REQUIRE(ConnectForLogin(L"127.0.0.1", server.port, ConnectionKind::GameServer));
        REQUIRE(Settles([this] { return server.TakesClient(); }));
        LogIn = 2;
        ServerDrops();
    }
    ~LostClient()
    {
        if (SocketClient != nullptr)
        {
            SocketClient->Close();
        }
        // The world notices the loss and starts a reconnect, which the cancel ends.
        Settles(
            [this]
            {
                manager.RequestCancel();
                return !manager.IsActive() && SceneFlag != MAIN_SCENE;
            });
        DeleteSocket();
        manager.ClearSession();
        LoginSceneReconnect::Instance().Reset();
        CSceneUICoordinator::Instance().CloseMsgWin();
        Network::IncomingPacketQueue::Instance().Clear();
        GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
        g_sceneInit.ResetAll();
        SocketClient = m_socket;
        LogIn = m_logIn;
        SceneFlag = m_scene;
        CurrentProtocolState = m_protocolState;
        WorldTime = m_worldTime;
        g_bGameServerConnected = m_gameServerConnected;
    }
    LostClient(const LostClient&) = delete;
    LostClient& operator=(const LostClient&) = delete;

    GameServer server;
    ReconnectManager& manager = ReconnectManager::Instance();
    int logins = 0; // the server received

    // One frame of the main loop, as far as the reconnect goes through it.
    void Frame(double milliseconds = FrameMs)
    {
        WorldTime += milliseconds;
        Network::IncomingPacketQueue::Instance().DrainTo(ProcessPacketCallback);
        manager.Begin();
        CreateLoginScene();
        LeaveLoginSceneAfterLogin();
        manager.Update();
        if (SceneFlag == LOG_IN_SCENE)
        {
            LoginSceneReconnect::Instance().Update();
        }
        NoticeLossInWorld();
    }

    // Frames in which no game time passes, until the network has done its part.
    bool Settles(const std::function<bool()>& isDone, std::chrono::seconds limit = NetworkLimit)
    {
        const auto deadline = std::chrono::steady_clock::now() + limit;
        while (std::chrono::steady_clock::now() < deadline)
        {
            Frame(0.0);
            if (isDone())
            {
                return true;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        return false;
    }

    bool DialsAgain()
    {
        return Settles([this] { return server.TakesClient(); }, QuietTime);
    }

    void StartReconnect()
    {
        manager.RequestBegin();
        REQUIRE(manager.IsActive());
    }

    // The reconnect's next attempt, up to the login it sends; false when none comes.
    bool SendsLogin()
    {
        if (!Settles([this] { return server.TakesClient(); }))
        {
            return false;
        }
        server.Greet();
        if (!Settles([this] { return server.HasRequest(); }))
        {
            return false;
        }
        ++logins;
        return manager.GetPhase() == Phase::LoggingIn;
    }

    void ServerDrops()
    {
        server.CloseClient();
        REQUIRE(Settles(
            [] { return SocketClient == nullptr || SocketClient->State() == Network::ConnectionState::Closed; }));
    }

    // The server drops the client between two frames: the next frame already finds the connection closed.
    void ServerDropsBetweenFrames()
    {
        const auto& packets = Network::IncomingPacketQueue::Instance();
        REQUIRE(packets.GetStats().depth == 0);
        server.CloseClient();
        const auto deadline = std::chrono::steady_clock::now() + NetworkLimit;
        while (packets.GetStats().depth == 0 && std::chrono::steady_clock::now() < deadline)
        {
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        REQUIRE(packets.GetStats().depth == 1);
    }

    void ReachesCharacterScene()
    {
        server.AnswerLogin(0x01);
        REQUIRE(Settles([] { return SceneFlag == CHARACTER_SCENE; }));
        REQUIRE(LogIn == 2);
    }

    // Picks the character and loads the world; the server has not answered the join yet.
    void ReachesWorld()
    {
        wcscpy_s(CharactersClient[0].ID, L"Hero");
        CharactersClient[0].CtlCode = 0;
        CurrentProtocolState = RECEIVE_CHARACTERS_LIST;
        REQUIRE(Settles([] { return SceneFlag == LOADING_SCENE; }));
        Frame(60000.0); // a slow disk
        SceneFlag = MAIN_SCENE;
        CurrentProtocolState = REQUEST_JOIN_MAP_SERVER;
        Frame();
    }

    // ReceiveJoinMapServer(), without the world it fills.
    void ServerAnswersJoin()
    {
        CurrentProtocolState = RECEIVE_JOIN_MAP_SERVER;
        Frame();
    }

    bool WaitsForNextTry() const
    {
        return manager.IsActive() && (manager.GetPhase() == Phase::Retrying || manager.GetPhase() == Phase::Probing);
    }

    static bool ShowsNotice()
    {
        return UI::LoginScene::IsShowingMessage(MESSAGE_SERVER_LOST_RECONNECT);
    }

    static bool ShowsNotice(const wchar_t* text)
    {
        return ShowsNotice() && MessageReads(text);
    }

private:
    // CheckServerConnection(), in the world.
    void NoticeLossInWorld()
    {
        const bool isLost = SocketClient == nullptr || SocketClient->State() == Network::ConnectionState::Closed;
        if (isLost && SceneFlag == MAIN_SCENE && !manager.IsActive())
        {
            manager.RequestBegin();
        }
    }

    // PrepareSceneBeforeFrame() and CreateLogInScene(), without the world behind the windows.
    void CreateLoginScene()
    {
        if (SceneFlag != LOG_IN_SCENE || InitLogIn)
        {
            return;
        }
        InitLogIn = true;
        OpenLogoSceneData();
        CSceneUICoordinator::Instance().CreateLoginScene();
        if (!manager.IsActive() || !manager.ConnectsWithLoginScene() || !manager.CanDialCachedSession())
        {
            return;
        }
        auto standby = manager.TakeStandby();
        if (DialFreshAfterStandby(standby.present, standby.verdict))
        {
            ConnectForLogin(manager.GetServerIp(), manager.GetServerPort(), ConnectionKind::GameServer,
                            std::move(standby.connection));
        }
    }

    // NewMoveLogInScene(): a login that went through asks for the characters.
    static void LeaveLoginSceneAfterLogin()
    {
        if (SceneFlag == LOG_IN_SCENE && CurrentProtocolState == RECEIVE_LOG_IN_SUCCESS)
        {
            SceneFlag = CHARACTER_SCENE;
            CurrentProtocolState = REQUEST_CHARACTERS_LIST;
        }
    }

    ClientObjects m_objects;
    Connection* m_socket = SocketClient;
    int m_logIn = LogIn;
    EGameScene m_scene = SceneFlag;
    int m_protocolState = CurrentProtocolState;
    double m_worldTime = WorldTime;
    BOOL m_gameServerConnected = g_bGameServerConnected;
};
} // namespace

TEST_SUITE("Reconnect manager [reconnect]")
{
    TEST_CASE("a reconnect logs in again after a refusal that passes")
    {
        for (const BYTE refusal : {AlreadyConnected, ServerFull, ServerBusy})
        {
            CAPTURE(static_cast<int>(refusal));
            LostClient client;
            client.StartReconnect();
            REQUIRE(client.SendsLogin());

            client.server.AnswerLogin(refusal);
            client.Settles([] { return false; }, QuietTime);
            client.Frame(LoginTimeoutMs + 1.0);
            CHECK(client.manager.GetPhase() == Phase::Retrying);
            client.Frame(RetryIntervalMs + 1.0);
            CHECK(client.SendsLogin());
        }
    }

    TEST_CASE("a reconnect logs in again when the server drops it before the login's answer")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());

        client.ServerDrops();
        client.Frame(RetryIntervalMs + 1.0);
        CHECK(client.SendsLogin());
    }

    TEST_CASE("a reconnect logs in again when the server drops it on the character list")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());
        client.ReachesCharacterScene();

        SUBCASE("before the list arrived")
        {
            client.server.CloseClient();
        }
        SUBCASE("with the list there")
        {
            // A frame before the loss would look for the character in the list, which is empty here, and end the reconnect.
            client.ServerDropsBetweenFrames();
            CurrentProtocolState = RECEIVE_CHARACTERS_LIST;
        }
        SUBCASE("which never arrives")
        {
            client.Frame(LoginTimeoutMs + 1.0);
            client.server.CloseClient();
        }

        CHECK(client.Settles([] { return SceneFlag == LOG_IN_SCENE && LogIn == 0; }));
        client.Frame(RetryIntervalMs + 1.0);
        CHECK(client.SendsLogin());
    }

    TEST_CASE("the character list is torn down between frames, not by the update in the middle of one")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());
        client.ReachesCharacterScene();

        client.manager.RequestCancel();
        client.manager.Update();
        CHECK(SceneFlag == CHARACTER_SCENE);
        client.manager.Begin();
        CHECK(SceneFlag == LOG_IN_SCENE);
        CHECK(LogIn == 0);
        CHECK_FALSE(client.manager.IsActive());
    }

    TEST_CASE("a reconnect whose logins are never answered ends on the login screen")
    {
        LostClient client;
        client.StartReconnect();
        while (client.logins <= MaxReconnectLogins && client.manager.IsActive() && client.SendsLogin())
        {
            client.Frame(LoginTimeoutMs + 1.0);
            client.Frame(RetryIntervalMs + 1.0);
        }
        CHECK(client.logins == MaxReconnectLogins);
        CHECK_FALSE(client.manager.IsActive());
        CHECK_FALSE(client.DialsAgain());
        CHECK(LostClient::ShowsNotice());
    }

    TEST_CASE("a reconnect that may not dial its server any more ends on the login screen")
    {
        LostClient client;
        constexpr int FramesOfAMinute = 60;
        const auto forbidDialling = [] {
            GameLogic::SeasonNine::RealmSessionCache::Instance().BeginRefresh(
                GameLogic::SeasonNine::RealmKey::SeasonSix);
        };

        SUBCASE("while the world is still there")
        {
            forbidDialling();
            client.StartReconnect();
        }
        SUBCASE("between two logins")
        {
            client.StartReconnect();
            REQUIRE(client.SendsLogin());
            client.ServerDrops();
            forbidDialling();
        }

        for (int second = 0; second < FramesOfAMinute; ++second)
        {
            client.Frame(1000.0);
        }
        CHECK_FALSE(client.manager.IsActive());
        CHECK(SceneFlag == LOG_IN_SCENE);
        CHECK(LostClient::ShowsNotice());
    }

    TEST_CASE("the player stays on the character list when the reconnect can't enter with the character")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());
        client.ReachesCharacterScene();

        SUBCASE("it is gone") {}
        SUBCASE("it is blocked")
        {
            wcscpy_s(CharactersClient[0].ID, L"Hero");
            CharactersClient[0].CtlCode = CTLCODE_01BLOCKCHAR;
        }

        CurrentProtocolState = RECEIVE_CHARACTERS_LIST;
        for (int frame = 0; frame < 3; ++frame)
        {
            client.Frame();
        }
        CHECK_FALSE(client.manager.IsActive());
        CHECK(SceneFlag == CHARACTER_SCENE);
        REQUIRE(SocketClient != nullptr);
        CHECK(SocketClient->State() != Network::ConnectionState::Closed);
    }

    TEST_CASE("the notice of a reconnect that gave up on the login screen stays on the screen built after it")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());
        client.ServerDrops();
        REQUIRE(SceneFlag == LOG_IN_SCENE);

        // The server is gone: every dial fails from here on.
        client.manager.CacheServer(L"127.0.0.1", 1, GameLogic::SeasonNine::RealmSessionCache::Instance().Generation());
        for (int dial = 0; dial < 20 && client.manager.IsActive(); ++dial)
        {
            client.Frame(RetryIntervalMs + 1.0);
            client.Settles([&client] { return client.manager.GetPhase() != Phase::Connecting; });
        }
        REQUIRE_FALSE(client.manager.IsActive());
        for (int frame = 0; frame < 3; ++frame)
        {
            client.Frame();
        }
        CHECK(LostClient::ShowsNotice());
    }

    TEST_CASE("the teardown needs no connection object")
    {
        // A map server that could not be reached leaves none (FinishFailedConnect).
        LostClient client;
        DeleteSocket();
        REQUIRE(SocketClient == nullptr);
        client.manager.RequestReturnToLogin(LostIn::Characters);
        client.Frame();
        CHECK(SceneFlag == LOG_IN_SCENE);
        CHECK(LostClient::ShowsNotice());
    }

    TEST_CASE("a server that drops the client in every try to enter the world ends the reconnect")
    {
        LostClient client;
        double playedMs = 0.0;
        bool isJoinAnswered = false;
        SUBCASE("before it answers the join") {}
        SUBCASE("right after the join")
        {
            isJoinAnswered = true;
        }
        SUBCASE("some seconds after the join")
        {
            isJoinAnswered = true;
            playedMs = SettledMs / 2;
        }

        client.StartReconnect();
        constexpr int MoreThanAllowed = MaxReconnectLogins + 3;
        while (client.logins < MoreThanAllowed && client.manager.IsActive() && client.SendsLogin())
        {
            client.ReachesCharacterScene();
            client.ReachesWorld();
            if (isJoinAnswered)
            {
                client.ServerAnswersJoin();
                CHECK_FALSE(client.manager.IsActive());
                client.Frame(playedMs);
            }
            client.server.CloseClient();
            REQUIRE(client.Settles([&client] { return client.WaitsForNextTry() || SceneFlag == LOG_IN_SCENE; }));
            if (client.logins < MaxReconnectLogins)
            {
                CHECK(client.manager.GetCountdownSeconds() == 5); // no try without a pause
            }
            client.Frame(RetryIntervalMs + 1.0);
        }
        CHECK(client.logins == MaxReconnectLogins);
        CHECK_FALSE(client.manager.IsActive());
        CHECK_FALSE(client.DialsAgain());
        CHECK(SceneFlag == LOG_IN_SCENE);
        CHECK(LostClient::ShowsNotice(I18N::Game::YouAreDisconnectedFromTheServer));
    }

    TEST_CASE("the reconnect goes on until the server answered the join")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());
        client.ReachesCharacterScene();
        client.ReachesWorld();
        CHECK(client.manager.GetPhase() == Phase::Joining);

        SUBCASE("which it does")
        {
            client.ServerAnswersJoin();
            CHECK_FALSE(client.manager.IsActive());
        }
        SUBCASE("which it never does")
        {
            client.Frame(60000.0);
            REQUIRE(client.Settles([&client] { return client.WaitsForNextTry(); }));
            client.Frame(RetryIntervalMs + 1.0);
            CHECK(client.SendsLogin());
        }
    }

    TEST_CASE("a connection lost after a while of play starts a reconnect of its own")
    {
        LostClient client;
        client.StartReconnect();
        for (int round = 0; round < MaxReconnectLogins + 3; ++round)
        {
            REQUIRE(client.SendsLogin());
            client.ReachesCharacterScene();
            client.ReachesWorld();
            client.ServerAnswersJoin();
            client.Frame(SettledMs + 1.0);
            client.server.CloseClient(); // the next login comes without a frame that passes game time
        }
    }

    TEST_CASE("a server that needs a newer client ends the reconnect, and the player reads that")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.Settles([&client] { return client.server.TakesClient(); }));
        client.server.Greet(1);
        CHECK(client.Settles([&client] { return !client.manager.IsActive(); }));
        for (int second = 0; second < 60; ++second)
        {
            client.Frame(1000.0);
        }
        CHECK_FALSE(client.server.TakesClient());
        CHECK(UI::LoginScene::IsShowingMessage(MESSAGE_VERSION));
    }

    TEST_CASE("a kick ends a running reconnect, and the player reads that")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());
        SUBCASE("while it signs in") {}
        SUBCASE("on the character list")
        {
            client.ReachesCharacterScene();
        }
        SUBCASE("while the world loads")
        {
            client.ReachesCharacterScene();
            client.ReachesWorld();
        }

        client.server.Kick();
        client.server.HangUp();
        CHECK(client.Settles([&client] { return !client.manager.IsActive() && LostClient::ShowsNotice(); }));
        CHECK(LostClient::ShowsNotice(I18N::Game::DisconnectedByTheHost));
        CHECK(SceneFlag == LOG_IN_SCENE);
    }

    TEST_CASE("an account blocked for some time ends the reconnect with that reason")
    {
        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());
        client.server.AnswerLogin(TemporarilyBlocked);
        CHECK(client.Settles([&client] { return !client.manager.IsActive() && g_MsgWin.IsVisible(); }));
        CHECK(UI::LoginScene::IsShowingMessage(RECEIVE_LOG_IN_FAIL_ID_BLOCK_TEMPORARY));
        CHECK(MessageReads(I18N::Game::AccountIsBlockedForSomeTime));
    }

    TEST_CASE("a reconnect whose realm is not the current one any more asks to sign in again")
    {
        LostClient client;
        const auto switchRealm = []
        {
            GameLogic::SeasonNine::RealmSessionCache::Instance().SwitchRealm(
                GameLogic::SeasonNine::RealmKey::SeasonNine, 44407);
        };
        client.StartReconnect();
        SUBCASE("while the world is still there")
        {
            switchRealm();
        }
        SUBCASE("between two logins")
        {
            REQUIRE(client.SendsLogin());
            client.ServerDrops();
            REQUIRE(client.manager.GetPhase() == Phase::Retrying);
            switchRealm();
        }
        client.Frame(RetryIntervalMs + 1.0);
        client.Settles([] { return LostClient::ShowsNotice(); });
        CHECK_FALSE(client.manager.IsActive());
        CHECK(LostClient::ShowsNotice(I18N::Game::DisconnectedSignInAgain));
    }

    TEST_CASE("a map server that can't be reached leaves a closed connection for the world to send to")
    {
        LostClient client;
        client.manager.RequestBegin(); // its dialog is up, so no message box
        REQUIRE(ConnectMapServerSocket(L"127.0.0.1", 1));
        // Windows alone tries a port nobody listens on for two seconds.
        const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(20);
        while (!SocketClient->FailedToOpen() && std::chrono::steady_clock::now() < deadline)
        {
            Network::IncomingPacketQueue::Instance().DrainTo(ProcessPacketCallback);
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        REQUIRE(SocketClient->FailedToOpen());

        CHECK_FALSE(FinishFailedConnect());
        REQUIRE(SocketClient != nullptr);
        CHECK(SocketClient->State() == Network::ConnectionState::Closed);
        MUHelper::g_MuHelper.TriggerStop();
    }

    TEST_CASE("the end of a session leaves nothing of the password")
    {
        LostClient client;
        const auto holds = [&client](const wchar_t* text)
        {
            const auto* bytes = reinterpret_cast<const char*>(&client.manager);
            const std::string_view object(bytes, sizeof(client.manager));
            return object.find(std::string_view(reinterpret_cast<const char*>(text), wcslen(text) * sizeof(wchar_t))) !=
                   std::string_view::npos;
        };
        REQUIRE(holds(L"ecret"));

        SUBCASE("cleared")
        {
            client.manager.ClearSession();
        }
        SUBCASE("replaced by a shorter one")
        {
            client.manager.CacheCredentials(L"player", L"s");
        }
        CHECK_FALSE(holds(L"ret"));
    }

    TEST_CASE("the login screen's texts are there in Vietnamese")
    {
        LostClient client;
        client.manager.RequestReturnToLogin(LostIn::Characters);
        client.Frame();
        const std::string previousLocale = I18N::GetCurrentLocale();
        const auto textIn = [](const char* locale, int code)
        {
            I18N::SetLocale(locale);
            CSceneUICoordinator::Instance().PopUpMsgWin(code);
            return std::wstring(g_MsgWin.MessageLine(0)) + g_MsgWin.MessageLine(1);
        };

        std::vector<int> codes{
            MESSAGE_WAIT,    MESSAGE_SERVER_BUSY, MESSAGE_SERVER_LOST,    MESSAGE_SERVER_LOST_RECONNECT,
            MESSAGE_VERSION, MESSAGE_INPUT_ID,    MESSAGE_INPUT_PASSWORD, MESSAGE_BLOCKED_CHARACTER};
        for (int code = RECEIVE_LOG_IN_FAIL_PASSWORD; code <= RECEIVE_LOG_IN_FAIL_ID_BLOCK_TEMPORARY; ++code)
        {
            if (code != RECEIVE_LOG_IN_FAIL_DATE) // nothing shows it
            {
                codes.push_back(code);
            }
        }
        for (const int code : codes)
        {
            CAPTURE(code);
            CHECK(textIn("en", code) != textIn("vi", code));
        }

        const wchar_t* const* const texts[] = {
            &I18N::Game::Cancel,
            &I18N::Game::PleaseDownloadTheNewVersion,
            &I18N::Game::Account,
            &I18N::Game::Password,
            &I18N::Game::LoginRememberUsername,
            &I18N::Game::LoginRememberPassword,
            &I18N::Game::LoginTrustWarning,
            &I18N::Game::VerifyingYourAccount,
            &I18N::Game::YouAreConnectedToTheServer,
            &I18N::Game::SinceHelheimServer,
            &I18N::Game::TendsToBeCrowded,
            &I18N::Game::WeRecommendThatYouUseOtherServers,
            &I18N::Game::SystemMenu,
            &I18N::Game::ExitGame,
            &I18N::Game::SelectServer,
            &I18N::Game::Option385,
            &I18N::Game::Close388,
            &I18N::Game::Credits,
        };
        for (const wchar_t* const* text : texts)
        {
            I18N::SetLocale("en");
            const std::wstring english = *text;
            INFO(std::string(english.begin(), english.end()));
            I18N::SetLocale("vi");
            CHECK(english != *text);
        }
        I18N::SetLocale(previousLocale.c_str());
    }

    TEST_CASE("F5 70 language sync fires on reconnect join, return to character list, and map-server switch")
    {
        struct LocaleGuard
        {
            std::wstring prevLocale = GameConfig::GetInstance().GetUILocale();
            LocaleGuard() { GameConfig::GetInstance().SetUILocale(L"vi"); }
            ~LocaleGuard() { GameConfig::GetInstance().SetUILocale(prevLocale); }
        } localeGuard;

        LostClient client;
        client.StartReconnect();
        REQUIRE(client.SendsLogin());
        client.ReachesCharacterScene();
        REQUIRE(client.Settles([&] { return client.server.CountAccountLanguagePackets("vi") >= 1; }));

        SUBCASE("reconnect world join resyncs F5 70")
        {
            client.server.ClearReceived();
            client.ReachesWorld();
            client.ServerAnswersJoin();
            CHECK(client.Settles([&] { return client.server.CountAccountLanguagePackets("vi") >= 1; }));
        }

        SUBCASE("returning to character list resyncs F5 70")
        {
            client.ReachesWorld();
            client.ServerAnswersJoin();
            client.server.ClearReceived();
            client.server.SendLogOutToCharSelect();
            CHECK(client.Settles([&] { return SceneFlag == CHARACTER_SCENE && client.server.CountAccountLanguagePackets("vi") >= 1; }));
        }

        SUBCASE("map-server change authentication resyncs F5 70")
        {
            client.server.ClearReceived();
            MServerInfo info{};
            std::snprintf(info.m_szMapSvrIpAddress.data(), info.m_szMapSvrIpAddress.size(), "127.0.0.1");
            info.m_wMapSvrPort = client.server.port;
            g_csMapServer.SetHeroID(const_cast<wchar_t*>(L"Hero"));
            g_csMapServer.SetServerInfo(info);
            g_csMapServer.SendChangeMapServer();
            CHECK(client.Settles([&] { return client.server.CountAccountLanguagePackets("vi") >= 1; }));
            g_csMapServer.Init();
        }
    }
}
