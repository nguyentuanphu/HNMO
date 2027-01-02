// doctest unit tests for uncovered functions changed since release/1.0.8 across
// first login, reconnect, and character selection/creation (Round 3).
//
// Run: ctest --test-dir <build directory> --build-config Release -R "round3"

#include "stdafx.h"

#include "doctest.h"

#include "../data/ExecutableConfigFile.h"
#include "Character/CharMakeWin.h"
#include "Core/Globals/_enum.h"
#include "Core/Text/Utf8.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "Data/GameConfig/GameConfigConstants.h"
#include "Data/GameConfig/GameConfigValidation.h"
#include "Data/Translation/MultiLanguage.h"
#include "Dotnet/Connection.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzOpenData.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "I18N/All.h"
#include "Network/IncomingPacketQueue.h"
#include "Network/Reconnect/GameLoginSceneLink.h"
#include "Network/Reconnect/LoginSceneReconnect.h"
#include "Network/Reconnect/ReconnectManager.h"
#include "Network/Server/CSMapServer.h"
#include "Network/Server/ClientDeviceId.h"
#include "Network/Server/ServerListManager.h"
#include "Network/Server/WSclient.h"
#include "Render/Models/ZzzBMD.h"
#include "Render/Sprites/GpuUploadSkip.h"
#include "Render/Textures/TextureFailure.h"
#include "Render/Textures/ZzzTexture.h"
#include "Scenes/SceneCommon.h"
#include "Scenes/SceneCore.h"
#include "Scenes/SeasonNineSceneState.h"
#include "UI/Core/SceneUICoordinator.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Windows/LoginInputFilter.h"
#include "UI/Windows/LoginSceneUpdates.h"
#include "UI/Windows/LoginWin.h"
#include "UI/Windows/MsgWin.h"
#include "UI/Windows/ServerSelWin.h"
#include "World/MapInfra/MapManager.h"
#include "World/MapInfra/SeasonNineScenes.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <memory>
#include <random>
#include <string>
#include <string_view>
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

extern int LogIn;
extern BOOL g_bGameServerConnected;
extern CHARACTER CharacterView;

void ReceiveCharacterCard_New(const BYTE* ReceiveBuffer);

namespace
{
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

std::string GetEnvString(const char* name)
{
    const char* value = std::getenv(name);
    return value != nullptr ? std::string(value) : std::string();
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

class ScopedEnvVar
{
public:
    explicit ScopedEnvVar(const char* name) : m_name(name), m_previous(GetEnvString(name))
    {
        const char* raw = std::getenv(name);
        m_hadValue = (raw != nullptr);
    }

    ~ScopedEnvVar()
    {
        if (m_hadValue)
        {
            SetEnvString(m_name.c_str(), m_previous.c_str());
        }
        else
        {
            SetEnvString(m_name.c_str(), "");
        }
    }

    ScopedEnvVar(const ScopedEnvVar&) = delete;
    ScopedEnvVar& operator=(const ScopedEnvVar&) = delete;

private:
    std::string m_name;
    std::string m_previous;
    bool m_hadValue = false;
};

class ScopedLocaleAndConfig
{
public:
    ScopedLocaleAndConfig()
        : m_prevI18nLocale(I18N::GetCurrentLocale() != nullptr ? I18N::GetCurrentLocale() : "en")
    {
    }

    ~ScopedLocaleAndConfig()
    {
        I18N::SetLocale(m_prevI18nLocale.c_str());
    }

    void WriteConfig(const std::string& text) const
    {
        m_configFile.Write(text);
        GameConfig::GetInstance().Load();
    }

    ScopedLocaleAndConfig(const ScopedLocaleAndConfig&) = delete;
    ScopedLocaleAndConfig& operator=(const ScopedLocaleAndConfig&) = delete;

private:
    ExecutableConfigFile m_configFile;
    std::string m_prevI18nLocale;
};

class ScopedCurrentPath
{
public:
    explicit ScopedCurrentPath(const std::filesystem::path& target)
        : m_previous(std::filesystem::current_path())
    {
        std::filesystem::current_path(target);
    }

    ~ScopedCurrentPath()
    {
        std::error_code ignored;
        std::filesystem::current_path(m_previous, ignored);
    }

    ScopedCurrentPath(const ScopedCurrentPath&) = delete;
    ScopedCurrentPath& operator=(const ScopedCurrentPath&) = delete;

private:
    std::filesystem::path m_previous;
};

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

bool MessageReads(const wchar_t* text)
{
    return WithoutSpaces(std::wstring(g_MsgWin.MessageLine(0)) + g_MsgWin.MessageLine(1)) == WithoutSpaces(text);
}

// Loopback peer accepting a single TCP client and decoding XOR32-wrapped C1 packets.
class LoopbackGamePeer
{
public:
    LoopbackGamePeer()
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

    ~LoopbackGamePeer()
    {
        CloseClient();
        CloseSocketHandle(m_listener);
#ifdef _WIN32
        WSACleanup();
#endif
    }

    LoopbackGamePeer(const LoopbackGamePeer&) = delete;
    LoopbackGamePeer& operator=(const LoopbackGamePeer&) = delete;

    unsigned short port = 0;

    bool Accept(std::chrono::milliseconds limit = std::chrono::seconds(5))
    {
        const auto deadline = std::chrono::steady_clock::now() + limit;
        while (std::chrono::steady_clock::now() < deadline)
        {
            if (IsReadable(m_listener))
            {
                CloseClient();
                m_client = accept(m_listener, nullptr, nullptr);
                return m_client != NoSocket;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        return false;
    }

    void Drain()
    {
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
        }
    }

    void ClearReceived()
    {
        Drain();
        m_received.clear();
    }

    // Decodes C1 packets wrapped by ConnectionManager's PipelinedXor32Encryptor (headerSize=2).
    std::vector<std::vector<BYTE>> DecodeC1Packets()
    {
        Drain();
        static constexpr std::array<BYTE, 32> kXor32Key{
            0xAB, 0x11, 0xCD, 0xFE, 0x18, 0x23, 0xC5, 0xA3,
            0xCA, 0x33, 0xC1, 0xCC, 0x66, 0x67, 0x21, 0xF3,
            0x32, 0x12, 0x15, 0x35, 0x29, 0xFF, 0xFE, 0x1D,
            0x44, 0xEF, 0xCD, 0x41, 0x26, 0x3C, 0x4E, 0x4D,
        };
        std::vector<std::vector<BYTE>> out;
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
            std::vector<BYTE> pkt(m_received.begin() + static_cast<std::ptrdiff_t>(pos),
                                  m_received.begin() + static_cast<std::ptrdiff_t>(pos + packetSize));
            if (prefix == 0xC1 && packetSize >= 3)
            {
                for (size_t i = packetSize - 1; i >= 3; --i)
                {
                    pkt[i] = static_cast<BYTE>(pkt[i] ^ pkt[i - 1] ^ kXor32Key[i % 32]);
                }
            }
            out.push_back(std::move(pkt));
            pos += packetSize;
        }
        return out;
    }

    bool WaitForPackets(const std::function<bool(const std::vector<std::vector<BYTE>>&)>& pred,
                        std::chrono::milliseconds limit = std::chrono::seconds(5))
    {
        const auto deadline = std::chrono::steady_clock::now() + limit;
        while (std::chrono::steady_clock::now() < deadline)
        {
            Network::IncomingPacketQueue::Instance().DrainTo(ProcessPacketCallback);
            if (pred(DecodeC1Packets()))
            {
                return true;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        return false;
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

    Socket m_listener = NoSocket;
    Socket m_client = NoSocket;
    std::vector<BYTE> m_received;
};

struct ScopedSocketAndProtocol
{
    Connection* prevSocket = SocketClient;
    int prevLogIn = LogIn;
    int prevState = CurrentProtocolState;
    EGameScene prevScene = SceneFlag;
    BOOL prevGameServerConnected = g_bGameServerConnected;
    bool prevInitLogin = InitLogIn;

    ~ScopedSocketAndProtocol()
    {
        DeleteSocket();
        SocketClient = prevSocket;
        LogIn = prevLogIn;
        CurrentProtocolState = prevState;
        SceneFlag = prevScene;
        g_bGameServerConnected = prevGameServerConnected;
        InitLogIn = prevInitLogin;
        Network::IncomingPacketQueue::Instance().Clear();
        GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
        GameLogic::SeasonNine::ClientState().Reset();
    }
};

class TestCharMakeWin : public CCharMakeWin
{
public:
    using CCharMakeWin::RequestCreateCharacter;
    using CCharMakeWin::SelectJob;
    using CCharMakeWin::SetCharNameForTesting;

    CLASS_TYPE SelectedJob() const { return m_nSelJob; }
    void SetSelectedJob(CLASS_TYPE job)
    {
        for (auto& state : m_aJobState)
            state.checked = false;
        m_nSelJob = job;
        m_aJobState[job].checked = true;
    }
    bool IsJobEnabled(int idx) const { return m_aJobState[idx].enabled; }
    bool IsJobChecked(int idx) const { return m_aJobState[idx].checked; }
};
} // namespace

TEST_CASE("LoginInputFilter validates and filters account names and passwords [login][round3]")
{
    using namespace UI::Login;

    // Account bytes: strictly ASCII alphanumeric.
    CHECK(IsAllowedAccountByte('A'));
    CHECK(IsAllowedAccountByte('Z'));
    CHECK(IsAllowedAccountByte('a'));
    CHECK(IsAllowedAccountByte('z'));
    CHECK(IsAllowedAccountByte('0'));
    CHECK(IsAllowedAccountByte('9'));
    CHECK_FALSE(IsAllowedAccountByte(' '));
    CHECK_FALSE(IsAllowedAccountByte('_'));
    CHECK_FALSE(IsAllowedAccountByte('-'));
    CHECK_FALSE(IsAllowedAccountByte(0x80));

    CHECK_FALSE(HasDisallowedAccountByte("Player01"));
    CHECK(HasDisallowedAccountByte("player 01"));
    CHECK(HasDisallowedAccountByte("ng\xC6\xB0\xE1\xBB\x9Di"));

    bool stripped = true;
    CHECK(FilterAccountNameUtf8("Hero01", 10, stripped) == "Hero01");
    CHECK_FALSE(stripped);

    // Pure length truncation keeps strippedInvalid false.
    CHECK(FilterAccountNameUtf8("Hero12345678", 10, stripped) == "Hero123456");
    CHECK_FALSE(stripped);

    // Invalid bytes stripped before and after maxLength set strippedInvalid true.
    CHECK(FilterAccountNameUtf8("He!ro_\xC3\xA9" "01", 10, stripped) == "Hero01");
    CHECK(stripped);

    CHECK(FilterAccountNameUtf8("Abcdef!", 4, stripped) == "Abcd");
    CHECK(stripped);

    // Password bytes: printable ASCII 0x20..0x7E inclusive.
    CHECK(IsAllowedPasswordByte(' '));
    CHECK(IsAllowedPasswordByte('~'));
    CHECK_FALSE(IsAllowedPasswordByte(0x1F));
    CHECK_FALSE(IsAllowedPasswordByte(0x7F));
    CHECK_FALSE(IsAllowedPasswordByte(0x80));

    CHECK_FALSE(HasDisallowedPasswordByte("Pass!@# 123~"));
    CHECK(HasDisallowedPasswordByte("pass\tword"));
    CHECK(HasDisallowedPasswordByte("m\xE1\xBA\xADt"));

    CHECK(FilterPasswordUtf8("P@ss word!", 20, stripped) == "P@ss word!");
    CHECK_FALSE(stripped);

    CHECK(FilterPasswordUtf8("0123456789ABCDEF", 8, stripped) == "01234567");
    CHECK_FALSE(stripped);

    CHECK(FilterPasswordUtf8("ab\ncd\x7F" "ef\xC3\xA1", 10, stripped) == "abcdef");
    CHECK(stripped);
}

TEST_CASE("SendClientDeviceId sends persisted UUID v4 over game socket and guards null socket [login][reconnect][round3]")
{
    ScopedLocaleAndConfig configGuard;
    ScopedSocketAndProtocol socketGuard;

    // 1. Null SocketClient must return safely without generating/writing a device ID.
    SocketClient = nullptr;
    configGuard.WriteConfig("");
    SendClientDeviceId();
    CHECK(GameConfig::GetInstance().GetConfigPath().string().size() > 0);

    // 2. Live connection sends 0xC1 0x28 0xF5 0x71 <36-byte UUID v4> and reuses the persisted UUID.
    LoadManagedLibrary();
    REQUIRE(hnmo_client_library_handle != nullptr);

    LoopbackGamePeer peer;
    SocketClient = new Connection(u"127.0.0.1", peer.port, true, nullptr);
    REQUIRE(peer.Accept());

    SendClientDeviceId();
    std::string sentId;
    const bool gotFirst = peer.WaitForPackets([&](const auto& packets) {
        for (const auto& pkt : packets)
        {
            if (pkt.size() == 40 && pkt[0] == 0xC1 && pkt[2] == 0xF5 && pkt[3] == 0x71)
            {
                sentId.assign(reinterpret_cast<const char*>(pkt.data() + 4), 36);
                return true;
            }
        }
        return false;
    });
    REQUIRE(gotFirst);
    const std::wstring wideSentId(sentId.begin(), sentId.end());
    CHECK(GameConfigValidation::IsDeviceId(wideSentId));

    // Second call must reuse the exact same persisted device ID.
    peer.ClearReceived();
    SendClientDeviceId();
    std::string secondId;
    const bool gotSecond = peer.WaitForPackets([&](const auto& packets) {
        for (const auto& pkt : packets)
        {
            if (pkt.size() == 40 && pkt[0] == 0xC1 && pkt[2] == 0xF5 && pkt[3] == 0x71)
            {
                secondId.assign(reinterpret_cast<const char*>(pkt.data() + 4), 36);
                return true;
            }
        }
        return false;
    });
    REQUIRE(gotSecond);
    CHECK(secondId == sentId);
}

TEST_CASE("SyncAccountLanguageToGameServer respects null socket, default locale, explicit en, and vi [login][reconnect][round3]")
{
    ScopedLocaleAndConfig configGuard;
    ScopedSocketAndProtocol socketGuard;

    // Null SocketClient is a safe no-op.
    SocketClient = nullptr;
    GameConfig::GetInstance().SetUILocale(L"vi");
    CHECK_NOTHROW(SyncAccountLanguageToGameServer());

    LoadManagedLibrary();
    REQUIRE(hnmo_client_library_handle != nullptr);

    LoopbackGamePeer peer;
    SocketClient = new Connection(u"127.0.0.1", peer.port, true, nullptr);
    REQUIRE(peer.Accept());

    const auto countF570 = [](const std::vector<std::vector<BYTE>>& packets, std::string_view lang) {
        size_t count = 0;
        for (const auto& pkt : packets)
        {
            if (pkt.size() == 12 && pkt[0] == 0xC1 && pkt[2] == 0xF5 && pkt[3] == 0x70)
            {
                const std::string actual(reinterpret_cast<const char*>(pkt.data() + 4),
                                         strnlen(reinterpret_cast<const char*>(pkt.data() + 4), 8));
                if (actual == lang)
                    ++count;
            }
        }
        return count;
    };

    // Unset explicit locale (fresh config with no [UI] Locale) must not send F5 70.
    configGuard.WriteConfig("");
    REQUIRE_FALSE(GameConfig::GetInstance().HasExplicitUILocale());
    REQUIRE_FALSE(GameConfig::GetInstance().IsVietnamese());
    peer.ClearReceived();
    SyncAccountLanguageToGameServer();
    std::this_thread::sleep_for(std::chrono::milliseconds(50));
    CHECK(countF570(peer.DecodeC1Packets(), "en") == 0);
    CHECK(countF570(peer.DecodeC1Packets(), "vi") == 0);

    // Explicit English locale sends F5 70 "en".
    peer.ClearReceived();
    GameConfig::GetInstance().SetUILocale(L"en");
    SyncAccountLanguageToGameServer();
    CHECK(peer.WaitForPackets([&](const auto& pkts) { return countF570(pkts, "en") == 1; }));

    // Vietnamese locale sends F5 70 "vi".
    peer.ClearReceived();
    GameConfig::GetInstance().SetUILocale(L"vi");
    SyncAccountLanguageToGameServer();
    CHECK(peer.WaitForPackets([&](const auto& pkts) { return countF570(pkts, "vi") == 1; }));
}

TEST_CASE("ServerSelWin UpdateDisplay syncs host world names and channels across all 4 realms in EN and VI [login][round3]")
{
    ScopedCurrentPath binDir(MU_BIN_DIR);
    ScopedLocaleAndConfig configGuard;
    ScopedSocketAndProtocol socketGuard;

    auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    cache.ClearAll();

    Data::ServerList::ServerListData baseList;
    Data::ServerList::VipType vipGold;
    vipGold.id = "gold";
    vipGold.name.Set("en", "Gold");
    vipGold.name.Set("vi", "Vàng");
    baseList.vipTypes.push_back(vipGold);

    Data::ServerList::ServerGroup group0;
    group0.id = 0;
    group0.name = "LocalFallback";
    group0.channels[0].pvp = true;
    group0.channels[0].vip = "";
    group0.channels[1].pvp = false;
    group0.channels[1].vip = "gold";
    baseList.groups.push_back(group0);

    g_ServerListManager->SetServerList(baseList);
    g_ServerListManager->InsertServerGroup(0, 10); // group 0 channel 1
    g_ServerListManager->InsertServerGroup(1, 20); // group 0 channel 2

    struct RealmSpec
    {
        GameLogic::SeasonNine::RealmKey key;
        uint16_t port;
        const char* seasonStr;
        const char* nameEn;
        const char* nameVi;
    };
    const std::array<RealmSpec, 4> realms{{
        {GameLogic::SeasonNine::RealmKey::SeasonSix, 44406, "s6", "Lorencia S6", "Lorencia S6 VI"},
        {GameLogic::SeasonNine::RealmKey::SeasonNine, 44506, "s9", "Acheron S9", "Acheron S9 VI"},
        {GameLogic::SeasonNine::RealmKey::Arena, 44606, "arena", "Champions Arena", "Dau Truong"},
        {GameLogic::SeasonNine::RealmKey::Classic, 44706, "classic", "Classic 0.97d", "Co Dien 0.97d"},
    }};

    for (const auto& realm : realms)
    {
        CAPTURE(realm.seasonStr);
        cache.SwitchRealm(realm.key, realm.port);

        GameLogic::SeasonNine::WebsiteDataSnapshot snap;
        snap.ok = true;
        GameLogic::SeasonNine::WebsiteWorldInfo world;
        world.worldId = std::string(realm.seasonStr) + "-1";
        world.season = realm.seasonStr;
        world.nameEn = realm.nameEn;
        world.nameVi = realm.nameVi;
        world.isRunning = true;
        world.isOpen = true;
        world.serverIds = {0, 1};
        snap.worlds.push_back(world);

        GameLogic::SeasonNine::WebsiteServerInfo ch0;
        ch0.id = 0;
        ch0.vipOnly = true;
        ch0.pvpEnabled = false;
        GameLogic::SeasonNine::WebsiteServerInfo ch1;
        ch1.id = 1;
        ch1.vipOnly = false;
        ch1.pvpEnabled = true;
        snap.servers = {ch0, ch1};
        cache.SetWebsiteData(realm.key, snap);

        for (const char* locale : {"en", "vi"})
        {
            I18N::SetLocale(locale);
            g_ServerSelWin.UpdateDisplay();

            CServerGroup* grp = nullptr;
            g_ServerListManager->SetFirst();
            REQUIRE(g_ServerListManager->GetNext(grp));
            REQUIRE(grp != nullptr);

            const std::wstring expectedName = Core::Text::FromUtf8(
                std::string_view(locale) == "vi" ? realm.nameVi : realm.nameEn);
            CHECK(std::wstring(grp->m_szName) == expectedName);
            REQUIRE(grp->GetServerSize() == 2);
            CHECK(grp->GetServerInfo(0)->m_channel.vip == "gold");
            CHECK_FALSE(grp->GetServerInfo(0)->m_channel.pvp);
            CHECK(grp->GetServerInfo(1)->m_channel.vip.empty());
            CHECK(grp->GetServerInfo(1)->m_channel.pvp);
        }
    }

    // Switching to a realm with no website snapshot clears both host names and host channels.
    cache.SwitchRealm(GameLogic::SeasonNine::RealmKey::SeasonSix, 44406);
    I18N::SetLocale("en");
    g_ServerSelWin.UpdateDisplay();

    CServerGroup* clearedGrp = nullptr;
    g_ServerListManager->SetFirst();
    REQUIRE(g_ServerListManager->GetNext(clearedGrp));
    CHECK(std::wstring(clearedGrp->m_szName) == L"LocalFallback");
    CHECK(clearedGrp->GetServerInfo(0)->m_channel.vip.empty());
    CHECK(clearedGrp->GetServerInfo(0)->m_channel.pvp);
    CHECK(clearedGrp->GetServerInfo(1)->m_channel.vip == "gold");
    CHECK_FALSE(clearedGrp->GetServerInfo(1)->m_channel.pvp);

    g_ServerListManager->Release();
    g_ServerSelWin.UpdateDisplay();
}

TEST_CASE("ServerSelWin ConnectToServer rejects unvalidated realm in EN and VI and guards null log box [login][round3]")
{
    ScopedCurrentPath binDir(MU_BIN_DIR);
    ScopedLocaleAndConfig configGuard;
    ScopedSocketAndProtocol socketGuard;

    auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    cache.ClearAll();

    Data::ServerList::ServerListData list;
    Data::ServerList::ServerGroup group;
    group.id = 0;
    group.name = "World1";
    list.groups.push_back(group);
    g_ServerListManager->SetServerList(list);
    g_ServerListManager->InsertServerGroup(0, 10);
    g_ServerSelWin.UpdateDisplay();

    // Put active realm into unvalidated (refresh-pending) state so CanDialConnectEndpoint is false.
    cache.SwitchRealm(GameLogic::SeasonNine::RealmKey::SeasonSix, 44406);
    cache.BeginRefresh(GameLogic::SeasonNine::RealmKey::SeasonSix);
    REQUIRE_FALSE(cache.CanDialConnectEndpoint(GameLogic::SeasonNine::RealmKey::SeasonSix));

    // 1. Before CreateGameWindows(), g_pSystemLogBox is nullptr: must not crash.
    CHECK_FALSE(g_ServerSelWin.SelectServer(L"World1", 0));

    // 2. With g_pSystemLogBox initialized, verify EN and VI messages across all 4 realms.
    ClientObjects clientObjects;
    CreateGameWindows();
    REQUIRE(g_pSystemLogBox != nullptr);

    for (const auto realm : {GameLogic::SeasonNine::RealmKey::SeasonSix, GameLogic::SeasonNine::RealmKey::SeasonNine,
                            GameLogic::SeasonNine::RealmKey::Arena, GameLogic::SeasonNine::RealmKey::Classic})
    {
        cache.SwitchRealm(realm, 44406);
        cache.BeginRefresh(realm);

        I18N::SetLocale("en");
        g_strSelectedML = L"Eng";
        g_pSystemLogBox->ClearAll();
        CHECK_FALSE(g_ServerSelWin.SelectServer(L"World1", 0));
        CHECK(g_pSystemLogBox->CheckChatRedundancy(L"Selected server is not validated for the active server.", 1));

        I18N::SetLocale("vi");
        g_strSelectedML = L"Vie";
        g_pSystemLogBox->ClearAll();
        CHECK_FALSE(g_ServerSelWin.SelectServer(L"World1", 0));
        CHECK(g_pSystemLogBox->CheckChatRedundancy(
            L"M\u00E1y ch\u1EE7 \u0111\u00E3 ch\u1ECDn ch\u01B0a \u0111\u01B0\u1EE3c x\u00E1c th\u1EF1c cho c\u1EE5m m\u00E1y ch\u1EE7 n\u00E0y.",
            1));
    }

    g_pSystemLogBox->ClearAll();
    g_strSelectedML = L"Eng";
    g_ServerListManager->Release();
    g_ServerSelWin.UpdateDisplay();
}

TEST_CASE("GameLoginSceneLink ShowNotice and IsScreenReady drive login-screen loss notices in EN and VI [reconnect][round3]")
{
    ScopedLocaleAndConfig configGuard;
    ScopedSocketAndProtocol socketGuard;
    ClientObjects clientObjects;
    CreateGameWindows();

    GameLoginSceneLink link;

    InitLogIn = false;
    SceneFlag = LOG_IN_SCENE;
    CHECK_FALSE(link.IsScreenReady());

    InitLogIn = true;
    SceneFlag = CHARACTER_SCENE;
    CHECK_FALSE(link.IsScreenReady());

    CSceneUICoordinator::Instance().CreateLoginScene();
    SceneFlag = LOG_IN_SCENE;
    CHECK(link.IsScreenReady());

    for (const char* locale : {"en", "vi"})
    {
        I18N::SetLocale(locale);

        link.ShowNotice(LossNotice::Disconnected);
        CHECK(link.IsFailureShown());
        CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_SERVER_LOST_RECONNECT);
        CHECK(MessageReads(I18N::Game::YouAreDisconnectedFromTheServer));
        link.HideFailure();

        link.ShowNotice(LossNotice::SignInAgain);
        CHECK(link.IsFailureShown());
        CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_SERVER_LOST_RECONNECT);
        CHECK(MessageReads(I18N::Game::DisconnectedSignInAgain));
        link.HideFailure();

        link.ShowNotice(LossNotice::Kicked);
        CHECK(link.IsFailureShown());
        CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_SERVER_LOST_RECONNECT);
        CHECK(MessageReads(I18N::Game::DisconnectedByTheHost));
        link.HideFailure();
    }

    CSceneUICoordinator::Instance().CloseMsgWin();
    CSceneUICoordinator::Instance().Release();
}

TEST_CASE("CSMapServer guards null socket and closes old socket without deleting on map-server switch [reconnect][round3]")
{
    ScopedLocaleAndConfig configGuard;
    ScopedSocketAndProtocol socketGuard;
    ClientObjects clientObjects;
    CreateGameWindows();

    g_csMapServer.Init();

    // 1. SendChangeMapServer returns safely when missing server info, logged out, or null SocketClient.
    SocketClient = nullptr;
    LogIn = 0;
    g_csMapServer.SendChangeMapServer();

    MServerInfo info{};
    std::snprintf(info.m_szMapSvrIpAddress.data(), info.m_szMapSvrIpAddress.size(), "127.0.0.1");
    info.m_wMapSvrPort = 1;
    g_csMapServer.SetServerInfo(info);
    g_csMapServer.SetHeroID(const_cast<wchar_t*>(L"Hero"));

    // LogIn == 0: ConnectChangeMapServer and SendChangeMapServer both no-op.
    g_csMapServer.ConnectChangeMapServer(info);
    g_csMapServer.SendChangeMapServer();
    CHECK(SocketClient == nullptr);

    // LogIn != 0 with null SocketClient: SendChangeMapServer must guard null SocketClient cleanly.
    LogIn = 1;
    g_csMapServer.SendChangeMapServer();
    CHECK(SocketClient == nullptr);

    // 2. ConnectChangeMapServer with live socket + unreachable port closes the old socket and keeps a Closed object.
    LoadManagedLibrary();
    REQUIRE(hnmo_client_library_handle != nullptr);

    LoopbackGamePeer peer;
    SocketClient = new Connection(u"127.0.0.1", peer.port, true, nullptr);
    REQUIRE(peer.Accept());

    const std::filesystem::path prevCwd = std::filesystem::current_path();
    const std::filesystem::path tempDir =
        std::filesystem::temp_directory_path() /
        ("hnmo_csmap_test_" + std::to_string(std::random_device{}()));
    std::filesystem::create_directories(tempDir / "Data");
    std::filesystem::current_path(tempDir);

    g_csMapServer.ConnectChangeMapServer(info);

    std::filesystem::current_path(prevCwd);
    std::error_code ignored;
    std::filesystem::remove_all(tempDir, ignored);

    REQUIRE(SocketClient != nullptr);
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(15);
    while (!SocketClient->FailedToOpen() && std::chrono::steady_clock::now() < deadline)
    {
        Network::IncomingPacketQueue::Instance().DrainTo(ProcessPacketCallback);
        std::this_thread::sleep_for(std::chrono::milliseconds(1));
    }
    CHECK(SocketClient->FailedToOpen());

    g_csMapServer.Init();
}

TEST_CASE("MsgWin handles 2-line buffer clearing, 3-char min length, temporary block, and null free message [login][character][round3]")
{
    ScopedLocaleAndConfig configGuard;
    ScopedSocketAndProtocol socketGuard;
    ClientObjects clientObjects;
    CreateGameWindows();

    // 1. Null pszMsg on MESSAGE_FREE_MSG_NOT_BTN must not crash, and MessageLine out-of-bounds returns L"".
    g_MsgWin.PopUp(MESSAGE_FREE_MSG_NOT_BTN, nullptr);
    CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_FREE_MSG_NOT_BTN);
    CHECK(std::wstring(g_MsgWin.MessageLine(0)).empty());
    CHECK(std::wstring(g_MsgWin.MessageLine(-1)).empty());
    CHECK(std::wstring(g_MsgWin.MessageLine(2)).empty());

    // 2. Long message followed by short 2-line MESSAGE_VERSION leaves zero trailing chars in either line.
    wchar_t longMsg[] = L"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
    g_MsgWin.PopUp(MESSAGE_FREE_MSG_NOT_BTN, longMsg);
    g_MsgWin.PopUp(MESSAGE_VERSION);
    CHECK(std::wstring(g_MsgWin.MessageLine(0)) == std::wstring(I18N::Game::NewVersionOfGameIsRequired));
    CHECK(std::wstring(g_MsgWin.MessageLine(1)) == std::wstring(I18N::Game::PleaseDownloadTheNewVersion));

    // 3. MESSAGE_MIN_LENGTH uses 3-letter wording in both EN and VI.
    for (const char* locale : {"en", "vi"})
    {
        I18N::SetLocale(locale);
        g_MsgWin.PopUp(MESSAGE_MIN_LENGTH);
        CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_MIN_LENGTH);
        CHECK(MessageReads(I18N::Game::TypeAtLeast3Letters));
        CHECK(std::wstring(g_MsgWin.MessageLine(0)).find(L'3') != std::wstring::npos);
    }

    // 4. RECEIVE_LOG_IN_FAIL_ID_BLOCK_TEMPORARY displays localized text and DismissMessage restores login window.
    for (const char* locale : {"en", "vi"})
    {
        I18N::SetLocale(locale);
        CurrentProtocolState = REQUEST_LOG_IN;
        g_LoginWin.Show(false);
        g_MsgWin.PopUp(RECEIVE_LOG_IN_FAIL_ID_BLOCK_TEMPORARY);
        CHECK(g_MsgWin.PendingMessageCode() == RECEIVE_LOG_IN_FAIL_ID_BLOCK_TEMPORARY);
        CHECK(MessageReads(I18N::Game::AccountIsBlockedForSomeTime));
        CHECK(g_MsgWin.DismissMessage());
        CHECK(CurrentProtocolState == RECEIVE_JOIN_SERVER_SUCCESS);
        CHECK(g_LoginWin.IsVisible());
    }

    g_LoginWin.Show(false);
    CSceneUICoordinator::Instance().CloseMsgWin();
}

TEST_CASE("ReceiveCharacterCard_New decodes all 4 character cards including Rage Fighter and guards null [character][round3]")
{
    const CHARACTER_ENABLE saved = g_CharCardEnable;

    g_CharCardEnable.bCharacterEnable[0] = true;
    g_CharCardEnable.bCharacterEnable[1] = false;
    g_CharCardEnable.bCharacterEnable[2] = true;
    g_CharCardEnable.bCharacterEnable[3] = false;

    // Null buffer must return safely without changing state.
    ReceiveCharacterCard_New(nullptr);
    CHECK(g_CharCardEnable.bCharacterEnable[0]);
    CHECK_FALSE(g_CharCardEnable.bCharacterEnable[1]);
    CHECK(g_CharCardEnable.bCharacterEnable[2]);
    CHECK_FALSE(g_CharCardEnable.bCharacterEnable[3]);

    PHEADER_CHARACTERCARD pkt{};
    pkt.header.Code = 0xC1;
    pkt.header.Size = sizeof(pkt);
    pkt.header.HeadCode = 0xDE;

    // Single cards: MG (0), DL (1), Summoner (2), Rage Fighter (3).
    pkt.CharacterCard = CLASS_DARK_CARD;
    ReceiveCharacterCard_New(reinterpret_cast<const BYTE*>(&pkt));
    CHECK(g_CharCardEnable.bCharacterEnable[0]);
    CHECK_FALSE(g_CharCardEnable.bCharacterEnable[1]);
    CHECK_FALSE(g_CharCardEnable.bCharacterEnable[2]);
    CHECK_FALSE(g_CharCardEnable.bCharacterEnable[3]);

    pkt.CharacterCard = CLASS_RAGEFIGHTER_CARD;
    ReceiveCharacterCard_New(reinterpret_cast<const BYTE*>(&pkt));
    CHECK_FALSE(g_CharCardEnable.bCharacterEnable[0]);
    CHECK_FALSE(g_CharCardEnable.bCharacterEnable[1]);
    CHECK_FALSE(g_CharCardEnable.bCharacterEnable[2]);
    CHECK(g_CharCardEnable.bCharacterEnable[3]);

    // Combined bitmask unlocks all 4 card classes.
    pkt.CharacterCard = CLASS_SUMMONER_CARD | CLASS_DARK_LORD_CARD | CLASS_DARK_CARD | CLASS_RAGEFIGHTER_CARD;
    ReceiveCharacterCard_New(reinterpret_cast<const BYTE*>(&pkt));
    for (int i = 0; i < CLASS_CHARACTERCARD_TOTALCNT; ++i)
    {
        CHECK(g_CharCardEnable.bCharacterEnable[i]);
    }

    g_CharCardEnable = saved;
}

TEST_CASE("CharMakeWin enforces 3-char minimum, Classic class limits, and null-socket safety [character][round3]")
{
    ScopedLocaleAndConfig configGuard;
    ScopedSocketAndProtocol socketGuard;
    ClientObjects clientObjects;
    CreateGameWindows();

    const CHARACTER_ENABLE savedCards = g_CharCardEnable;
    const CLASS_TYPE savedViewClass = CharacterView.Class;
    const BYTE savedViewSkin = CharacterView.Skin;

    CSceneUICoordinator::Instance().CreateLoginScene();
    TestCharMakeWin makeWin;
    makeWin.Create();
    struct CharSceneCleanup
    {
        TestCharMakeWin& win;
        ~CharSceneCleanup()
        {
            CSceneUICoordinator::Instance().GetNewStyleMng().RemoveUIObj(&win);
            CSceneUICoordinator::Instance().CloseMsgWin();
            CSceneUICoordinator::Instance().Release();
        }
    } charCleanup{makeWin};
    auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();

    // Unlock all 4 card classes.
    for (int i = 0; i < CLASS_CHARACTERCARD_TOTALCNT; ++i)
    {
        g_CharCardEnable.bCharacterEnable[i] = true;
    }

    // Out-of-bounds SelectJob must be ignored safely.
    makeWin.SetSelectedJob(CLASS_KNIGHT);
    makeWin.SelectJob(-1);
    makeWin.SelectJob(MAX_CLASS);
    CHECK(makeWin.SelectedJob() == CLASS_KNIGHT);

    // S6, S9, and Arena enable all classes when cards are unlocked.
    for (const auto realm : {GameLogic::SeasonNine::RealmKey::SeasonSix,
                            GameLogic::SeasonNine::RealmKey::SeasonNine,
                            GameLogic::SeasonNine::RealmKey::Arena})
    {
        cache.SwitchRealm(realm, 44406);
        makeWin.UpdateDisplay();
        for (int cls = 0; cls < MAX_CLASS; ++cls)
        {
            CHECK(makeWin.IsJobEnabled(cls));
        }
        makeWin.RmlClickJob(CLASS_RAGEFIGHTER);
        CHECK(makeWin.SelectedJob() == CLASS_RAGEFIGHTER);
    }

    // Classic 0.97d disables Dark Lord, Summoner, and Rage Fighter, resetting selection to Knight.
    cache.SwitchRealm(GameLogic::SeasonNine::RealmKey::Classic, 44706);
    makeWin.SetSelectedJob(CLASS_RAGEFIGHTER);
    makeWin.UpdateDisplay();
    CHECK(makeWin.SelectedJob() == CLASS_KNIGHT);
    CHECK(makeWin.IsJobEnabled(CLASS_DARK));
    CHECK_FALSE(makeWin.IsJobEnabled(CLASS_DARK_LORD));
    CHECK_FALSE(makeWin.IsJobEnabled(CLASS_SUMMONER));
    CHECK_FALSE(makeWin.IsJobEnabled(CLASS_RAGEFIGHTER));

    makeWin.RmlClickJob(CLASS_DARK_LORD);
    CHECK(makeWin.SelectedJob() == CLASS_KNIGHT);
    makeWin.RmlClickJob(CLASS_DARK);
    CHECK(makeWin.SelectedJob() == CLASS_DARK);

    // Name validation: 2 chars fails with MESSAGE_MIN_LENGTH, space fails, symbol fails.
    cache.SwitchRealm(GameLogic::SeasonNine::RealmKey::SeasonSix, 44406);
    makeWin.UpdateDisplay();
    I18N::SetLocale("en");

    makeWin.SetCharNameForTesting("Ab");
    makeWin.RequestCreateCharacter();
    CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_MIN_LENGTH);
    CHECK(MessageReads(I18N::Game::TypeAtLeast3Letters));
    CSceneUICoordinator::Instance().CloseMsgWin();

    makeWin.SetCharNameForTesting("Ab c");
    makeWin.RequestCreateCharacter();
    CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_ID_SPACE_ERROR);
    CSceneUICoordinator::Instance().CloseMsgWin();

    makeWin.SetCharNameForTesting("Ab!c");
    makeWin.RequestCreateCharacter();
    CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_SPECIAL_NAME);
    CSceneUICoordinator::Instance().CloseMsgWin();

    // Valid 3-char name passes validation; null SocketClient must not crash.
    SocketClient = nullptr;
    CurrentProtocolState = RECEIVE_CHARACTERS_LIST;
    makeWin.SetCharNameForTesting("Abc");
    makeWin.RequestCreateCharacter();
    CHECK(CurrentProtocolState == RECEIVE_CHARACTERS_LIST);

    // Live SocketClient sends 0xF3 0x01 CreateCharacter packet for 3-char name "Abc".
    LoadManagedLibrary();
    REQUIRE(hnmo_client_library_handle != nullptr);
    LoopbackGamePeer peer;
    SocketClient = new Connection(u"127.0.0.1", peer.port, true, nullptr);
    REQUIRE(peer.Accept());

    makeWin.SetCharNameForTesting("Abc");
    makeWin.RequestCreateCharacter();
    CHECK(CurrentProtocolState == REQUEST_CREATE_CHARACTER);
    CHECK(g_MsgWin.PendingMessageCode() == MESSAGE_WAIT);
    const bool sentCreate = peer.WaitForPackets([](const auto& packets) {
        for (const auto& pkt : packets)
        {
            if (pkt.size() == 15 && pkt[0] == 0xC1 && pkt[2] == 0xF3 && pkt[3] == 0x01)
            {
                const std::string name(reinterpret_cast<const char*>(pkt.data() + 4),
                                       strnlen(reinterpret_cast<const char*>(pkt.data() + 4), 10));
                return name == "Abc";
            }
        }
        return false;
    });
    CHECK(sentCreate);

    CSceneUICoordinator::Instance().CloseMsgWin();
    g_CharCardEnable = savedCards;
    CharacterView.Class = savedViewClass;
    CharacterView.Skin = savedViewSkin;
}

TEST_CASE("SeasonNineScene computes Dinorant height, login reload, and persists all 4 realms [character][login][round3]")
{
    ScopedLocaleAndConfig configGuard;
    ScopedEnvVar realmEnv(CfgFiles::CfgEnvHnmoRealm);

    const int prevWorld = gMapManager.WorldActive;
    auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    cache.ClearAll();

    // 1. CharacterHeight returns 163.0f outside S9 character scene, 169.5f / 194.5f inside S9 character scene.
    gMapManager.WorldActive = WD_74NEW_CHARACTER_SCENE;
    Scenes::SeasonNineScene::SetLoaded(WD_74NEW_CHARACTER_SCENE, false);
    CHECK(Scenes::SeasonNineScene::CharacterHeight(false) == doctest::Approx(163.0f));
    CHECK(Scenes::SeasonNineScene::CharacterHeight(true) == doctest::Approx(163.0f));

    Scenes::SeasonNineScene::SetLoaded(WD_74NEW_CHARACTER_SCENE, true);
    CHECK(Scenes::SeasonNineScene::CharacterHeight(false) == doctest::Approx(World::SeasonNineScenes::CharacterBaseHeight));
    CHECK(Scenes::SeasonNineScene::CharacterHeight(true) == doctest::Approx(World::SeasonNineScenes::CharacterDinorantHeight));

    gMapManager.WorldActive = WD_0LORENCIA;
    CHECK(Scenes::SeasonNineScene::CharacterHeight(true) == doctest::Approx(163.0f));

    // 2. LoginSceneNeedsReload detects S6 <-> S9 change when login scene is active.
    const auto disc = GameLogic::SeasonNine::ParseSeasonsJson(
        R"({"s6":true,"s9":true,"arena":true,"classic":true,"connect":{"s6":44406,"s9":44506,"arena":44606,"classic":44706}})");
    REQUIRE(disc.ok);
    gMapManager.WorldActive = WD_73NEW_LOGIN_SCENE;
    Scenes::SeasonNineScene::SetLoaded(WD_73NEW_LOGIN_SCENE, false);
    cache.SwitchRealm(GameLogic::SeasonNine::RealmKey::SeasonSix, 44406);
    cache.SetDiscovery(disc);
    CHECK_FALSE(Scenes::SeasonNineScene::LoginSceneNeedsReload());

    cache.SwitchRealm(GameLogic::SeasonNine::RealmKey::SeasonNine, 44506);
    cache.SetDiscovery(disc);
    CHECK(Scenes::SeasonNineScene::LoginSceneNeedsReload());

    cache.SwitchRealm(GameLogic::SeasonNine::RealmKey::Classic, 44706);
    cache.SetDiscovery(disc);
    CHECK_FALSE(Scenes::SeasonNineScene::LoginSceneNeedsReload());

    // 3. RealmChosen persists the season key for all 4 realms.
    const struct
    {
        GameLogic::SeasonNine::RealmKey key;
        const wchar_t* expected;
    } realmKeys[] = {
        {GameLogic::SeasonNine::RealmKey::SeasonSix, L"s6"},
        {GameLogic::SeasonNine::RealmKey::SeasonNine, L"s9"},
        {GameLogic::SeasonNine::RealmKey::Arena, L"arena"},
        {GameLogic::SeasonNine::RealmKey::Classic, L"classic"},
    };
    for (const auto& entry : realmKeys)
    {
        cache.SwitchRealm(entry.key, 44406);
        Scenes::SeasonNineScene::RealmChosen();
        CHECK(GameConfig::GetInstance().GetLastRealm() == entry.expected);
    }

    gMapManager.WorldActive = prevWorld;
    cache.ClearAll();
}
