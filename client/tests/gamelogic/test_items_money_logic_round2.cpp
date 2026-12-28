// Unit tests for items and money game logic, UI item tooltips, MixMgr, repair/free-ticket calculations,
// PentagramTexts helpers, and WSclient item/price/period packet dispatch (Candidates 3, 6, 7, 8, 10).

#include "stdafx.h"
#include "doctest.h"

#include "Character/CharacterManager.h"
#include "Core/Globals/_enum.h"
#include "Core/Platform/ProcessLocale.h"
#include "Core/Text/Utf8.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Core/Utilities/_GlobalFunctions.h"
#include "Data/DataHandler/ItemData/ItemDataHandler.h"
#include "Data/DataHandler/MonsterData/MonsterDataHandler.h"
#include "Data/DataHandler/SkillData/SkillDataHandler.h"
#include "Data/GameData/ItemData/ItemDatabase.h"
#include "Data/GameData/ItemData/ItemDescriptionPlaceholders.h"
#include "Data/Translation/ItemTextExpansion.h"
#include "Data/Translation/MultiLanguage.h"
#include "Dotnet/Connection.h"
#include "Dotnet/PacketFunctions_ClientToServer.h"
#include "Engine/Object/ItemTooltipValues.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInfomation.h"
#include "Engine/Object/ZzzInventory.h"
#include "GameLogic/Buffs/w_BuffStateSystem.h"
#include "GameLogic/Events/EventLevelBands.h"
#include "GameLogic/Items/CSItemOption.h"
#include "GameLogic/Items/ItemAddOptioninfo.h"
#include "GameLogic/Items/ItemStackLimits.h"
#include "GameLogic/Items/MixMgr.h"
#include "GameLogic/SeasonNine/PentagramTexts.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "GameShop/InGameShop.h"
#include "GameShop/InGameShopSystem.h"
#include "GameShop/ShopListManager/ShopPackage.h"
#include "I18N/All.h"
#include "Network/IncomingPacketQueue.h"
#include "Network/Server/SocketSystem.h"
#include "Network/Server/WSclient.h"
#include "Render/Models/ZzzBMD.h"
#include "Render/Sprites/GpuUploadSkip.h"
#include "Render/Textures/TextureFailure.h"
#include "Render/Textures/ZzzTexture.h"
#include "Scenes/SceneCore.h"
#include "UI/Core/UIManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Dialogs/GenericConfirmDialog.h"
#include "UI/Inventory/ItemMng.h"
#include "UI/Inventory/MixInventory.h"
#include "UI/Inventory/MyInventory.h"
#include "UI/Inventory/UIJewelHarmony.h"
#include "UI/NPCs/NPCShop.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <clocale>
#include <cstddef>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <ctime>
#include <filesystem>
#include <memory>
#include <span>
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

// Free packet handlers and state defined in Network/Server/WSclient.cpp.
extern BOOL g_bGameServerConnected;
void ReceiveMixPreview(std::span<const BYTE> ReceiveBuffer);
void ReceiveIGS_Prices(std::span<const BYTE> message);
bool ReceivePeriodItemList(const BYTE* pReceiveBuffer);

namespace
{
constexpr auto NetworkWaitLimit = std::chrono::seconds(10);

#ifdef _WIN32
using SocketHandle = SOCKET;
constexpr SocketHandle InvalidSocketHandle = INVALID_SOCKET;
void CloseSocketHandle(SocketHandle handle)
{
    closesocket(handle);
}
#else
using SocketHandle = int;
constexpr SocketHandle InvalidSocketHandle = -1;
void CloseSocketHandle(SocketHandle handle)
{
    close(handle);
}
#endif

class Round2Environment
{
public:
    static Round2Environment& Instance()
    {
        static Round2Environment env;
        return env;
    }

    CHARACTER* Characters() const { return m_characters.get(); }
    CHARACTER_MACHINE* Machine() const { return m_machine.get(); }

    void ResetHeroAndEquipment()
    {
        ::CharactersClient = m_characters.get();
        ::Hero = &m_characters[0];
        ::CharacterMachine = m_machine.get();
        ::CharacterAttribute = &m_machine->Character;
        m_machine->Init();
        ::Hero->Class = CLASS_KNIGHT;
        ::CharacterAttribute->Class = CLASS_KNIGHT;
        ::CharacterAttribute->Level = 100;
        ::AllRepairGold = 0;
    }

    void EnsureBuffSystem()
    {
        if (!g_BuffSystem)
        {
            const std::filesystem::path savedDir = std::filesystem::current_path();
            const std::wstring savedMl = g_strSelectedML;
            std::filesystem::current_path(std::filesystem::path(MU_BIN_DIR));
            g_strSelectedML = L"Eng";
            g_BuffSystem = BuffStateSystem::Make();
            g_strSelectedML = savedMl;
            std::filesystem::current_path(savedDir);
            m_madeBuffSystem = true;
        }
    }

private:
    Round2Environment()
        : m_previousDirectory(std::filesystem::current_path()),
          m_previousCLocale(std::setlocale(LC_ALL, nullptr) ? std::setlocale(LC_ALL, nullptr) : "C"),
          m_previousLanguage(g_strSelectedML),
          m_previousCharacters(CharactersClient),
          m_previousHero(Hero),
          m_previousMachine(CharacterMachine),
          m_previousAttribute(CharacterAttribute),
          m_previousModels(Models),
          m_previousItems(ItemAttribute),
          m_previousSkills(SkillAttribute),
          m_previousHarmony(g_pUIJewelHarmonyinfo),
          m_previousAddOptions(g_pItemAddOptioninfo)
    {
        mu::log::Init();
        Core::Platform::ApplyProcessLocale();

        m_characters = std::make_unique<CHARACTER[]>(MAX_CHARACTERS_CLIENT + 1);
        m_machine = std::make_unique<CHARACTER_MACHINE>();
        m_models = std::make_unique<BMD[]>(MAX_MODELS + 1024);
        m_items.assign(MAX_ITEM, ITEM_ATTRIBUTE{});
        m_skills = std::make_unique<SKILL_ATTRIBUTE[]>(MAX_SKILLS);

        CharactersClient = m_characters.get();
        Hero = m_characters.get();
        CharacterMachine = m_machine.get();
        CharacterAttribute = &m_machine->Character;
        m_machine->Init();
        Models = m_models.get();
        ItemAttribute = m_items.data();
        SkillAttribute = m_skills.get();

        std::filesystem::current_path(std::filesystem::path(MU_BIN_DIR));
        g_strSelectedML = L"Eng";
        m_multiLanguage = std::make_unique<CMultiLanguage>(g_strSelectedML);
        I18N::SetLocale("en");

        std::string errorMessage;
        REQUIRE(g_ItemDataHandler.Load(errorMessage));

        wchar_t path[MAX_PATH]{};
        mu_swprintf(path, L"Data\\Local\\%ls\\Skill_%ls.bmd", g_strSelectedML.c_str(), g_strSelectedML.c_str());
        g_SkillDataHandler.Load(path);
        mu_swprintf(path, L"Data\\Local\\%ls\\SocketItem_%ls.bmd", g_strSelectedML.c_str(), g_strSelectedML.c_str());
        g_SocketItemMgr.OpenSocketItemScript(path);
        g_csItemOption.OpenItemSetScript();

        std::string monsterError;
        g_MonsterDataHandler.Load(monsterError);

        g_pUIJewelHarmonyinfo = JewelHarmonyInfo::MakeInfo();
        g_pItemAddOptioninfo = ItemAddOptioninfo::MakeInfo();
        EnsureBuffSystem();
        g_MixRecipeMgr.LoadData();

        LoadManagedLibrary();
        REQUIRE(hnmo_client_library_handle != nullptr);

        Render::Sprites::SetGpuUploadsSkipped(true);
        Render::Textures::SetTextureErrorCollector([](const std::string&) {});
        REQUIRE(LoadBitmap(L"Interface\\message_back.tga", BITMAP_MESSAGE_WIN));
        REQUIRE(g_pNewUISystem->Create());
        REQUIRE(g_pNewUISystem->LoadMainSceneInterface());
        ResetHeroAndEquipment();
    }

    ~Round2Environment()
    {
        g_pNewUISystem->Release();
        Data::Translation::ItemTexts::SetNameResolver(nullptr);
        I18N::SetLocale("en");

        if (m_madeBuffSystem)
        {
            g_BuffSystem.reset();
        }
        delete g_pUIJewelHarmonyinfo;
        delete g_pItemAddOptioninfo;
        g_pUIJewelHarmonyinfo = m_previousHarmony;
        g_pItemAddOptioninfo = m_previousAddOptions;

        SkillAttribute = m_previousSkills;
        ItemAttribute = m_previousItems;
        Models = m_previousModels;
        CharacterAttribute = m_previousAttribute;
        CharacterMachine = m_previousMachine;
        Hero = m_previousHero;
        CharactersClient = m_previousCharacters;
        g_strSelectedML = m_previousLanguage;

        m_multiLanguage.reset();
        std::setlocale(LC_ALL, m_previousCLocale.c_str());
        std::filesystem::current_path(m_previousDirectory);
    }

    Round2Environment(const Round2Environment&) = delete;
    Round2Environment& operator=(const Round2Environment&) = delete;

    std::filesystem::path m_previousDirectory;
    std::string m_previousCLocale;
    std::wstring m_previousLanguage;
    std::unique_ptr<CMultiLanguage> m_multiLanguage;

    std::unique_ptr<CHARACTER[]> m_characters;
    std::unique_ptr<CHARACTER_MACHINE> m_machine;
    std::unique_ptr<BMD[]> m_models;
    std::vector<ITEM_ATTRIBUTE> m_items;
    std::unique_ptr<SKILL_ATTRIBUTE[]> m_skills;

    CHARACTER* m_previousCharacters = nullptr;
    CHARACTER* m_previousHero = nullptr;
    CHARACTER_MACHINE* m_previousMachine = nullptr;
    CHARACTER_ATTRIBUTE* m_previousAttribute = nullptr;
    BMD* m_previousModels = nullptr;
    ITEM_ATTRIBUTE* m_previousItems = nullptr;
    SKILL_ATTRIBUTE* m_previousSkills = nullptr;
    JewelHarmonyInfo* m_previousHarmony = nullptr;
    ItemAddOptioninfo* m_previousAddOptions = nullptr;
    bool m_madeBuffSystem = false;
};

struct UiLocaleGuard
{
    explicit UiLocaleGuard(const char* locale) : m_previous(I18N::GetCurrentLocale())
    {
        I18N::SetLocale(locale);
    }
    ~UiLocaleGuard()
    {
        I18N::SetLocale(m_previous.c_str());
    }
    UiLocaleGuard(const UiLocaleGuard&) = delete;
    UiLocaleGuard& operator=(const UiLocaleGuard&) = delete;

    std::string m_previous;
};

struct ClientStateSeasonGuard
{
    ClientStateSeasonGuard()
    {
        GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
        GameLogic::SeasonNine::SeasonNineClientState::Instance().Reset();
    }
    ~ClientStateSeasonGuard()
    {
        GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
        GameLogic::SeasonNine::SeasonNineClientState::Instance().Reset();
    }
    ClientStateSeasonGuard(const ClientStateSeasonGuard&) = delete;
    ClientStateSeasonGuard& operator=(const ClientStateSeasonGuard&) = delete;
};

void ApplySeasonPacket(std::string_view payload)
{
    const std::size_t pktSize = 5 + payload.size();
    std::vector<BYTE> packet{0xC2, static_cast<BYTE>(pktSize >> 8), static_cast<BYTE>(pktSize & 0xFF), 0xF5, 0x59};
    packet.insert(packet.end(), payload.begin(), payload.end());
    REQUIRE(GameLogic::SeasonNine::SeasonNineClientState::Instance().HandlePacket(
        packet.data(), static_cast<int32_t>(packet.size())));
}

// Builds a standard 5-byte extended item stream (CItemMng::CreateItemExtended).
std::array<BYTE, 5> MakeExtendedItemPacket(int group, int number, BYTE level = 0, BYTE durability = 1)
{
    return {
        static_cast<BYTE>(((group & 0xF) << 4) | ((number >> 8) & 0xF)),
        static_cast<BYTE>(number & 0xFF),
        level,
        durability,
        0,
    };
}

class TestableMixRecipes : public SEASON3A::CMixRecipes
{
public:
    using SEASON3A::CMixRecipes::CalcMixReqZen;
    using SEASON3A::CMixRecipes::CheckItem;
    using SEASON3A::CMixRecipes::CheckRecipeSub;
    using SEASON3A::CMixRecipes::EvaluateMixItems;

    BOOL RunCheckRecipeSub(std::size_t recipeIndex, int numItems, SEASON3A::CMixItem* items)
    {
        REQUIRE(recipeIndex < m_Recipes.size());
        return CheckRecipeSub(m_Recipes.begin() + static_cast<std::ptrdiff_t>(recipeIndex), numItems, items);
    }

    void SetCurMixIndexForZenTest(int indexOneBased, int successRate)
    {
        m_iCurMixIndex = indexOneBased;
        m_iSuccessRate = successRate;
    }

    DWORD TotalItemValue() const { return m_dwTotalItemValue; }
    DWORD ExcellentItemValue() const { return m_dwExcellentItemValue; }
    DWORD EquipmentItemValue() const { return m_dwEquipmentItemValue; }
    DWORD WingItemValue() const { return m_dwWingItemValue; }
    DWORD SetItemValue() const { return m_dwSetItemValue; }
    DWORD NonJewelItemValue() const { return m_dwTotalNonJewelItemValue; }
    BOOL FoundMixLuck() const { return m_bFindMixLuckItem; }
};

class TestableMixRecipeMgr : public SEASON3A::CMixRecipeMgr
{
public:
    void AddRecipeForMixType(int mixType, SEASON3A::MIX_RECIPE* recipe)
    {
        m_MixRecipe[mixType].AddRecipe(recipe);
    }
};

SEASON3A::MIX_RECIPE* MakeRecipe(int mixIndex, int mixId, BYTE zenType, DWORD zen, int maxRate)
{
    auto* recipe = new SEASON3A::MIX_RECIPE{};
    recipe->m_iMixIndex = mixIndex;
    recipe->m_iMixID = mixId;
    recipe->m_bRequiredZenType = zenType;
    recipe->m_dwRequiredZen = zen;
    recipe->m_iSuccessRate = maxRate;
    recipe->m_iNumRateData = 1;
    recipe->m_RateToken[0] = {SEASON3A::MRCP_MAXRATE, 0.f};
    return recipe;
}

class LoopbackGameConnection
{
public:
    LoopbackGameConnection()
    {
        Round2Environment::Instance();
#ifdef _WIN32
        WSADATA data{};
        REQUIRE(WSAStartup(MAKEWORD(2, 2), &data) == 0);
#endif
        m_listener = socket(AF_INET, SOCK_STREAM, 0);
        REQUIRE(m_listener != InvalidSocketHandle);

        sockaddr_in addr{};
        addr.sin_family = AF_INET;
        addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        REQUIRE(bind(m_listener, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) == 0);
        REQUIRE(listen(m_listener, 2) == 0);

#ifdef _WIN32
        int len = sizeof(addr);
#else
        socklen_t len = sizeof(addr);
#endif
        REQUIRE(getsockname(m_listener, reinterpret_cast<sockaddr*>(&addr), &len) == 0);
        const unsigned short port = ntohs(addr.sin_port);

        Network::IncomingPacketQueue::Instance().Clear();
        REQUIRE(ConnectForLogin(L"127.0.0.1", port, ConnectionKind::GameServer));

        const auto deadline = std::chrono::steady_clock::now() + NetworkWaitLimit;
        while (std::chrono::steady_clock::now() < deadline)
        {
            if (m_accepted == InvalidSocketHandle && IsReadable(m_listener))
            {
                m_accepted = accept(m_listener, nullptr, nullptr);
            }
            Network::IncomingPacketQueue::Instance().DrainTo(ProcessPacketCallback);
            if (m_accepted != InvalidSocketHandle && SocketClient != nullptr &&
                SocketClient->State() == Network::ConnectionState::Open)
            {
                break;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        REQUIRE(m_accepted != InvalidSocketHandle);
        REQUIRE(SocketClient != nullptr);
        REQUIRE(SocketClient->State() == Network::ConnectionState::Open);
    }

    ~LoopbackGameConnection()
    {
        DeleteSocket();
        Network::IncomingPacketQueue::Instance().Clear();
        if (m_accepted != InvalidSocketHandle)
        {
            CloseSocketHandle(m_accepted);
            m_accepted = InvalidSocketHandle;
        }
        if (m_listener != InvalidSocketHandle)
        {
            CloseSocketHandle(m_listener);
            m_listener = InvalidSocketHandle;
        }
        g_bGameServerConnected = m_previousGameServerConnected;
#ifdef _WIN32
        WSACleanup();
#endif
    }

    LoopbackGameConnection(const LoopbackGameConnection&) = delete;
    LoopbackGameConnection& operator=(const LoopbackGameConnection&) = delete;

    std::size_t DrainServerReceived()
    {
        while (m_accepted != InvalidSocketHandle && IsReadable(m_accepted))
        {
            char buffer[1024];
            const int n = recv(m_accepted, buffer, sizeof(buffer), 0);
            if (n <= 0)
            {
                break;
            }
            m_received.insert(m_received.end(), reinterpret_cast<const BYTE*>(buffer),
                              reinterpret_cast<const BYTE*>(buffer) + n);
        }
        return m_received.size();
    }

    bool WaitForOutboundGrowth(std::size_t previousSize)
    {
        const auto deadline = std::chrono::steady_clock::now() + NetworkWaitLimit;
        while (std::chrono::steady_clock::now() < deadline)
        {
            if (DrainServerReceived() > previousSize)
            {
                return true;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        return false;
    }

private:
    static bool IsReadable(SocketHandle s)
    {
        fd_set set;
        FD_ZERO(&set);
        FD_SET(s, &set);
        timeval tv{0, 0};
        return select(static_cast<int>(s) + 1, &set, nullptr, nullptr, &tv) == 1;
    }

    SocketHandle m_listener = InvalidSocketHandle;
    SocketHandle m_accepted = InvalidSocketHandle;
    BOOL m_previousGameServerConnected = g_bGameServerConnected;
    std::vector<BYTE> m_received;
};

void DispatchViaCallback(int32_t connectionHandle, std::span<const BYTE> bytes)
{
    auto pkt = std::make_unique<PacketInfo>();
    pkt->Event = Network::ConnectionEvent::None;
    pkt->ConnectionHandle = connectionHandle;
    pkt->Size = static_cast<int32_t>(bytes.size());
    pkt->ReceiveBuffer = std::make_unique<BYTE[]>(bytes.size());
    std::memcpy(pkt->ReceiveBuffer.get(), bytes.data(), bytes.size());
    ProcessPacketCallback(pkt.get());
}

void AppendLe32(std::vector<BYTE>& out, std::uint32_t value)
{
    out.push_back(static_cast<BYTE>(value & 0xFFu));
    out.push_back(static_cast<BYTE>((value >> 8) & 0xFFu));
    out.push_back(static_cast<BYTE>((value >> 16) & 0xFFu));
    out.push_back(static_cast<BYTE>((value >> 24) & 0xFFu));
}

void AppendLe16(std::vector<BYTE>& out, std::uint16_t value)
{
    out.push_back(static_cast<BYTE>(value & 0xFFu));
    out.push_back(static_cast<BYTE>((value >> 8) & 0xFFu));
}

std::vector<BYTE> MakeIgsPricesPacket(std::uint32_t listNumber, std::uint16_t totalCount, std::uint16_t firstIndex,
                                      std::span<const std::array<std::int32_t, 4>> entries)
{
    std::vector<BYTE> msg{0xC2, 0x00, 0x00, 0xD2, 0x16};
    AppendLe32(msg, listNumber);
    AppendLe16(msg, totalCount);
    AppendLe16(msg, firstIndex);
    AppendLe16(msg, static_cast<std::uint16_t>(entries.size()));
    for (const auto& entry : entries)
    {
        for (const std::int32_t field : entry)
        {
            AppendLe32(msg, static_cast<std::uint32_t>(field));
        }
    }
    msg[1] = static_cast<BYTE>((msg.size() >> 8) & 0xFFu);
    msg[2] = static_cast<BYTE>(msg.size() & 0xFFu);
    return msg;
}

std::vector<BYTE> MakeStackLimitsPacket(std::string_view jsonText)
{
    const std::size_t size = jsonText.size() + 6;
    std::vector<BYTE> pkt{0xC2, static_cast<BYTE>((size >> 8) & 0xFFu), static_cast<BYTE>(size & 0xFFu), 0xF5, 0x51};
    pkt.insert(pkt.end(), jsonText.begin(), jsonText.end());
    pkt.push_back(0);
    return pkt;
}
} // namespace

// =================================================================================================
// Candidate #3: GameLogic::SeasonNine::PentagramTexts uncovered helpers
// =================================================================================================
TEST_CASE("PentagramTexts element names cover valid, out-of-range, EN and VI [gamelogic][pentagram]")
{
    using GameLogic::SeasonNine::ElementName;

    CHECK(std::string_view(ElementName(1, false)) == "Fire");
    CHECK(std::string_view(ElementName(2, false)) == "Water");
    CHECK(std::string_view(ElementName(3, false)) == "Earth");
    CHECK(std::string_view(ElementName(4, false)) == "Wind");
    CHECK(std::string_view(ElementName(5, false)) == "Darkness");
    CHECK(std::string_view(ElementName(0, false)) == "None");
    CHECK(std::string_view(ElementName(-3, false)) == "None");
    CHECK(std::string_view(ElementName(6, false)) == "None");

    CHECK(std::string_view(ElementName(1, true)) == "Lửa");
    CHECK(std::string_view(ElementName(2, true)) == "Nước");
    CHECK(std::string_view(ElementName(3, true)) == "Đất");
    CHECK(std::string_view(ElementName(4, true)) == "Gió");
    CHECK(std::string_view(ElementName(5, true)) == "Bóng tối");
    CHECK(std::string_view(ElementName(0, true)) == "Không");
    CHECK(std::string_view(ElementName(99, true)) == "Không");
}

TEST_CASE("PentagramTexts BonusAgainst respects usable errtel cap and option index bands [gamelogic][pentagram]")
{
    using namespace GameLogic::SeasonNine;

    PentagramWornEntry worn;
    worn.usable = 2;

    ErrtelEntry slot0;
    slot0.options.push_back({10, 1, 7, ""});  // 9 + 1 (Fire attack)
    slot0.options.push_back({110, 2, 3, ""}); // 109 + 1 (Fire attack)
    slot0.options.push_back({60, 1, 5, ""});  // 59 + 1 (Fire defense)
    slot0.options.push_back({11, 1, 9, ""});  // 9 + 2 (Water attack, ignored for Fire)

    ErrtelEntry slot1;
    slot1.options.push_back({160, 3, 4, ""}); // 159 + 1 (Fire defense)

    ErrtelEntry beyondUsable;
    beyondUsable.options.push_back({10, 5, 100, ""});
    beyondUsable.options.push_back({60, 5, 200, ""});

    worn.errtels = {slot0, slot1, beyondUsable};

    const ElementBonus fire = BonusAgainst(worn, 1);
    CHECK(fire.attack == 10);
    CHECK(fire.defense == 9);

    const ElementBonus water = BonusAgainst(worn, 2);
    CHECK(water.attack == 9);
    CHECK(water.defense == 0);

    // Negative or zero usable errtels contribute zero bonus.
    worn.usable = 0;
    CHECK(BonusAgainst(worn, 1).attack == 0);
    CHECK(BonusAgainst(worn, 1).defense == 0);
    worn.usable = -2;
    CHECK(BonusAgainst(worn, 1).attack == 0);
}

TEST_CASE("PentagramTexts ErrtelLabel, PentagramLines and MixLabel localize EN and VI cleanly [gamelogic][pentagram]")
{
    using namespace GameLogic::SeasonNine;

    ErrtelEntry errtel;
    errtel.element = 1;
    errtel.options.push_back({1, 3, 10, ""});
    errtel.options.push_back({2, 5, 20, ""});
    CHECK(ErrtelLabel(errtel, false) == "Errtel Fire R2 +3 +5");
    CHECK(ErrtelLabel(errtel, true) == "Errtel Lửa B2 +3 +5");

    ErrtelEntry emptyErrtel;
    emptyErrtel.element = 99;
    CHECK(ErrtelLabel(emptyErrtel, false) == "Errtel None R0");
    CHECK(ErrtelLabel(emptyErrtel, true) == "Errtel Không B0");

    PentagramWornEntry worn;
    worn.number = 200;
    worn.element = 2;
    worn.usable = 2;
    worn.hasErrtel = {true, false, true};
    worn.errtels.resize(3);
    worn.errtels[0].number = 221;
    worn.errtels[0].options.push_back({1, 2, 15, "Elemental Dmg +%d"});
    worn.errtels[2].number = 222; // Beyond usable=2, must not appear.
    worn.set.push_back({1, true, {}});
    worn.set.push_back({2, false, {{221, 2, 3}}});
    worn.set.push_back({0, false, {}});  // Out of range, skipped.
    worn.set.push_back({99, false, {}}); // Out of range, skipped.

    const auto itemName = [](int num) { return "Item#" + std::to_string(num); };
    const auto enLines = PentagramLines(worn, itemName, false);
    REQUIRE(enLines.size() == 6);
    CHECK(enLines[0] == "Item#200 (Water)");
    CHECK(enLines[1] == "Set: Elemental damage +10%");
    CHECK(enLines[2] == "Set: Elemental defense +10% (needs Item#221 rank 2 +3)");
    CHECK(enLines[3] == "1. Item#221");
    CHECK(enLines[4] == "- Elemental Dmg +15 (+2)");
    CHECK(enLines[5] == "2. empty");

    const auto viLines = PentagramLines(worn, itemName, true);
    REQUIRE(viLines.size() == 6);
    CHECK(viLines[0] == "Item#200 (Nước)");
    CHECK(viLines[1].find("Bộ:") == 0);
    CHECK(viLines[2].find("(cần Item#221 bậc 2 +3)") != std::string::npos);
    CHECK(viLines[5] == "2. trống");

    PentagramMixEntry breakdown;
    breakdown.usesPentagram = true;
    breakdown.pentagramElement = 5;
    breakdown.pentagramName = "Muren's Book";
    CHECK(MixLabel(breakdown, false) == "Break down (Darkness)");
    CHECK(MixLabel(breakdown, true) == "Phân rã (Bóng tối)");

    PentagramMixEntry singleResult;
    singleResult.results.push_back({"Errtel of Anger", 100});
    CHECK(MixLabel(singleResult, false) == "Make Errtel of Anger");
    CHECK(MixLabel(singleResult, true) == "Ghép Errtel of Anger");

    PentagramMixEntry multiResult;
    multiResult.results.push_back({"Fire", 50});
    multiResult.results.push_back({"Water", 50});
    CHECK(MixLabel(multiResult, false) == "Make an Errtel");
    CHECK(MixLabel(multiResult, true) == "Ghép Errtel");
}

TEST_CASE("PentagramTexts card formatting handles rate precision, zen grouping, slot boundary and NPC fallback [gamelogic][pentagram]")
{
    using namespace GameLogic::SeasonNine;

    PentagramStateData state;
    state.enabled = true;
    state.hasTerms = true;
    state.mixNpc = 1;
    state.mixNpcName.clear(); // Falls back to Adniel.

    PentagramMixEntry mix;
    mix.slot = 11; // Below FirstBagSlot (12): clamped to row 1, col 1 if breakdown.
    mix.mix = 7;
    mix.zen = 1234567;
    mix.successRate = 505; // 5.05%
    mix.usesPentagram = true;
    mix.pentagramElement = 3;
    mix.pentagramName = "Book";
    mix.results.push_back({"Mithril", 1});
    mix.results.push_back({"Elixir", 2});
    state.mixes.push_back(mix);

    const auto cardEn = MakePentagramCard(state, PentagramCard::Kind::Mix, 11, 7, false);
    REQUIRE(cardEn);
    CHECK(cardEn->title == "Break down Book (Earth)");
    CHECK(cardEn->lines[0] == "Price: 1,234,567 Zen");
    CHECK(cardEn->lines[1] == "Success rate: 5.05%");
    CHECK(cardEn->lines[2] == "Where: next to Adniel");
    CHECK(cardEn->lines[3] == "Pentagram used up: row 1, column 1");
    CHECK(cardEn->lines[5].find("Mithril 33.33%") != std::string::npos);

    const auto cardVi = MakePentagramCard(state, PentagramCard::Kind::Mix, 11, 7, true);
    REQUIRE(cardVi);
    CHECK(cardVi->lines[3] == "Ngũ hành bị dùng hết: hàng 1, cột 1");
}

// =================================================================================================
// Candidate #6: MixMgr (stacked jewels, AddItem, CheckItem, CheckRecipeSub, EvaluateMixItems, CalcMixReqZen, ServerPreview)
// =================================================================================================
TEST_CASE("MixMgr stacks jewels by server rules and merges inventory entries accurately [gamelogic][mix]")
{
    Round2Environment::Instance();

    ITEM stackedBless{};
    stackedBless.Type = ITEM_JEWEL_OF_BLESS;
    stackedBless.Durability = 3;

    ITEM singleSoul{};
    singleSoul.Type = ITEM_JEWEL_OF_SOUL;
    singleSoul.Durability = 1;

    ITEM charmA{};
    charmA.Type = ITEM_TALISMAN_OF_LUCK;
    charmA.Durability = 4;

    ITEM charmB{};
    charmB.Type = ITEM_TALISMAN_OF_LUCK;
    charmB.Durability = 6;

    SEASON3A::CMixItemInventory inv;
    inv.AddItem(&stackedBless);
    REQUIRE(inv.GetNumMixItems() == 1);
    const SEASON3A::CMixItem* blessEntry = &inv.GetMixItems()[0];
    CHECK(blessEntry->m_bIsJewelItem == TRUE);
    CHECK(blessEntry->m_bCanStack == FALSE);
    CHECK(blessEntry->m_iCount == 1);
    CHECK(blessEntry->m_iMorePieces == 2);
    CHECK(blessEntry->m_dwMixValue == 100000u);
    CHECK(blessEntry->m_dwMorePiecesValue == 200000u);

    // Identical stacked jewel (same Type, Level, Durability) merges and sums counts/values.
    inv.AddItem(&stackedBless);
    CHECK(inv.GetNumMixItems() == 1);
    CHECK(inv.GetMixItems()[0].m_iCount == 2);
    CHECK(inv.GetMixItems()[0].m_iMorePieces == 4);
    CHECK(inv.GetMixItems()[0].m_dwMixValue == 200000u);
    CHECK(inv.GetMixItems()[0].m_dwMorePiecesValue == 400000u);

    // Different stacked durability stays a separate slot when m_bCanStack == FALSE.
    ITEM blessFive{};
    blessFive.Type = ITEM_JEWEL_OF_BLESS;
    blessFive.Durability = 5;
    inv.AddItem(&blessFive);
    CHECK(inv.GetNumMixItems() == 2);

    // Stackable items (m_bCanStack == TRUE) merge even across differing durabilities.
    inv.AddItem(&charmA);
    inv.AddItem(&charmB);
    CHECK(inv.GetNumMixItems() == 3);
    CHECK(inv.GetMixItems()[2].m_bCanStack == TRUE);
    CHECK(inv.GetMixItems()[2].m_iCount == 10);

    inv.AddItem(&singleSoul);
    CHECK(inv.GetNumMixItems() == 4);
    CHECK(inv.GetMixItems()[3].m_iMorePieces == 0);
}

TEST_CASE("MixMgr CheckItem, CheckRecipeSub, EvaluateMixItems and CalcMixReqZen cover edge cases [gamelogic][mix]")
{
    Round2Environment::Instance();

    TestableMixRecipes recipes;
    SEASON3A::MIX_RECIPE_ITEM req{};
    req.m_sTypeMin = ITEM_JEWEL_OF_BLESS;
    req.m_sTypeMax = ITEM_JEWEL_OF_BLESS;
    req.m_iLevelMin = 0;
    req.m_iLevelMax = 0;
    req.m_iOptionMin = 0;
    req.m_iOptionMax = 0;
    req.m_iDurabilityMin = 1;
    req.m_iDurabilityMax = 1; // Normal cap 1, bypassed for stacked jewels (m_iMorePieces > 0).
    req.m_iCountMin = 3;
    req.m_iCountMax = 3;

    ITEM blessStack3{};
    blessStack3.Type = ITEM_JEWEL_OF_BLESS;
    blessStack3.Durability = 3;
    SEASON3A::CMixItem stackedItem(&blessStack3, 100000);
    CHECK(recipes.CheckItem(req, stackedItem));

    // Unstackable item above m_iDurabilityMax fails CheckItem.
    ITEM sword{};
    sword.Type = ITEM_SHORT_SWORD;
    sword.Durability = 10;
    SEASON3A::MIX_RECIPE_ITEM swordReq{};
    swordReq.m_sTypeMin = ITEM_SHORT_SWORD;
    swordReq.m_sTypeMax = ITEM_SHORT_SWORD;
    swordReq.m_iLevelMin = 0;
    swordReq.m_iLevelMax = 15;
    swordReq.m_iOptionMin = 0;
    swordReq.m_iOptionMax = 28;
    swordReq.m_iDurabilityMin = 1;
    swordReq.m_iDurabilityMax = 5;
    swordReq.m_iCountMin = 1;
    swordReq.m_iCountMax = 1;
    SEASON3A::CMixItem swordMixItem(&sword, 5000);
    CHECK_FALSE(recipes.CheckItem(swordReq, swordMixItem));

    // CheckRecipeSub accepts 1 stacked jewel of 3 pieces to satisfy CountMin = 3.
    auto* r0 = MakeRecipe(0, 42, 'A', 50000, 90);
    r0->m_iNumMixSoruces = 1;
    r0->m_MixSources[0] = req;
    r0->m_bCharmOption = 'A';
    recipes.AddRecipe(r0);

    SEASON3A::CMixItem itemsForSub[2];
    itemsForSub[0] = stackedItem;
    itemsForSub[0].m_iTestCount = itemsForSub[0].m_iCount;
    CHECK(recipes.RunCheckRecipeSub(0, 1, itemsForSub) == TRUE);

    // Optional charm is accepted when m_bCharmOption == 'A', while extra non-charm item fails.
    ITEM charm{};
    charm.Type = ITEM_TALISMAN_OF_LUCK;
    charm.Durability = 2;
    itemsForSub[0] = stackedItem;
    itemsForSub[0].m_iTestCount = itemsForSub[0].m_iCount;
    itemsForSub[1] = SEASON3A::CMixItem(&charm, 0);
    itemsForSub[1].m_iTestCount = itemsForSub[1].m_iCount;
    CHECK(recipes.RunCheckRecipeSub(0, 2, itemsForSub) == TRUE);

    itemsForSub[0] = stackedItem;
    itemsForSub[0].m_iTestCount = itemsForSub[0].m_iCount;
    itemsForSub[1] = swordMixItem;
    itemsForSub[1].m_iTestCount = 1;
    CHECK(recipes.RunCheckRecipeSub(0, 2, itemsForSub) == FALSE);

    // EvaluateMixItems sums stacked m_dwMorePiecesValue + luck + wing + set + equipment + excellent.
    ITEM luckEquip{};
    luckEquip.Type = ITEM_SHORT_SWORD;
    luckEquip.Durability = 20;
    luckEquip.SpecialNum = 1;
    luckEquip.Special[0] = AT_LUCK;
    luckEquip.ExcellentFlags = 1;
    luckEquip.AncientDiscriminator = 1;
    std::array<SEASON3A::CMixItem, 2> evalItems{
        SEASON3A::CMixItem(&blessStack3, 100000),
        SEASON3A::CMixItem(&luckEquip, 25000),
    };
    recipes.EvaluateMixItems(static_cast<int>(evalItems.size()), evalItems.data());
    CHECK(recipes.FoundMixLuck() == TRUE);
    CHECK(recipes.EquipmentItemValue() == 25000u);
    CHECK(recipes.ExcellentItemValue() == 25000u);
    CHECK(recipes.SetItemValue() == 25000u);
    CHECK(recipes.NonJewelItemValue() == 25000u);
    CHECK(recipes.TotalItemValue() == 325000u);

    // CalcMixReqZen 'D' (Restore harmony price table + clamping) and boundary checks.
    auto* rZenB = MakeRecipe(1, 43, 'B', 1000, 80);
    auto* rZenD = MakeRecipe(2, 44, 'D', 0, 100);
    recipes.AddRecipe(rZenB);
    recipes.AddRecipe(rZenD);

    recipes.SetCurMixIndexForZenTest(1, 75);
    recipes.CalcMixReqZen(1, evalItems.data());
    CHECK(recipes.GetReqiredZen() == 50000u);

    recipes.SetCurMixIndexForZenTest(2, 60);
    recipes.CalcMixReqZen(1, evalItems.data());
    CHECK(recipes.GetReqiredZen() == 60000u);

    SEASON3A::CMixItem restoreItem{};
    restoreItem.m_wHarmonyOptionLevel = 0;
    recipes.SetCurMixIndexForZenTest(3, 100);
    recipes.CalcMixReqZen(1, &restoreItem);
    CHECK(recipes.GetReqiredZen() == 100000u);

    restoreItem.m_wHarmonyOptionLevel = 6;
    recipes.CalcMixReqZen(1, &restoreItem);
    CHECK(recipes.GetReqiredZen() == 200000u);

    restoreItem.m_wHarmonyOptionLevel = 99; // Clamped to max table index 13 -> 500000.
    recipes.CalcMixReqZen(1, &restoreItem);
    CHECK(recipes.GetReqiredZen() == 500000u);

    recipes.CalcMixReqZen(-1, &restoreItem);
    CHECK(recipes.GetReqiredZen() == 500000u);
    recipes.CalcMixReqZen(1, nullptr);
    CHECK(recipes.GetReqiredZen() == 500000u);
}

TEST_CASE("CMixRecipeMgr server preview overrides mix rate and zen only for matching ready items [gamelogic][mix]")
{
    Round2Environment::Instance();

    TestableMixRecipeMgr mgr;
    auto* recipe = MakeRecipe(0, 9, 'A', 400000, 80);
    recipe->m_iNumMixSoruces = 1;
    recipe->m_MixSources[0] = {ITEM_JEWEL_OF_BLESS, ITEM_JEWEL_OF_BLESS, 0, 0, 0, 0, 1, 1, 1, 1, 0};
    mgr.AddRecipeForMixType(SEASON3A::MIXTYPE_GOBLIN_NORMAL, recipe);
    mgr.SetMixType(SEASON3A::MIXTYPE_GOBLIN_NORMAL);

    ITEM bless{};
    bless.Type = ITEM_JEWEL_OF_BLESS;
    bless.Durability = 1;
    mgr.AddItemToMixItemInventory(&bless);
    mgr.CheckMixInventory();
    REQUIRE(mgr.IsReadyToMix() == TRUE);
    REQUIRE(mgr.GetCurMixID() == 9);
    CHECK_FALSE(mgr.GetServerPreview().has_value());
    CHECK(mgr.GetSuccessRate() == 80);
    CHECK(mgr.GetReqiredZen() == 400000);

    mgr.SetServerPreview(9, 55, 750000u);
    REQUIRE(mgr.GetServerPreview().has_value());
    CHECK(mgr.GetSuccessRate() == 55);
    CHECK(mgr.GetReqiredZen() == 750000);

    // Mismatched mix ID or item change clears preview override back to recipe defaults.
    mgr.SetServerPreview(10, 12, 999u);
    CHECK_FALSE(mgr.GetServerPreview().has_value());
    CHECK(mgr.GetSuccessRate() == 80);
    CHECK(mgr.GetReqiredZen() == 400000);

    mgr.SetServerPreview(9, 55, 750000u);
    mgr.ResetMixItemInventory();
    mgr.CheckMixInventory();
    CHECK(mgr.IsReadyToMix() == FALSE);
    CHECK_FALSE(mgr.GetServerPreview().has_value());
}

// =================================================================================================
// Candidate #7: ZzzInventory repair costs, RepairAllGold, and CaculateFreeTicketLevel across seasons
// =================================================================================================
TEST_CASE("CalcSelfRepairCost and ConvertRepairGold enforce MaxDurability guard, penalties, caps and rounding [gamelogic][repair]")
{
    Round2Environment::Instance();

    // Guard against division by zero / negative durability with MaxDurability == 0 (bug fix regression test).
    CHECK(CalcSelfRepairCost(10000, 0, 0, ITEM_SHORT_SWORD) == 0);
    CHECK(CalcSelfRepairCost(10000, -1, 0, ITEM_SHORT_SWORD) == 0);
    CHECK(CalcSelfRepairCost(10000, 5, -2, ITEM_SHORT_SWORD) == 0);

    // Full or excess durability costs nothing.
    CHECK(CalcSelfRepairCost(500000, 50, 50, ITEM_SHORT_SWORD) == 0);
    CHECK(CalcSelfRepairCost(500000, 60, 50, ITEM_SHORT_SWORD) == 0);

    // 400M value cap matches server RepairPrice logic.
    const int64_t atCap = CalcSelfRepairCost(400000000LL, 25, 50, ITEM_SHORT_SWORD);
    const int64_t aboveCap = CalcSelfRepairCost(900000000LL, 25, 50, ITEM_SHORT_SWORD);
    CHECK(atCap > 0);
    CHECK(atCap == aboveCap);

    // Zero durability broken multiplier: Dark Lord pets use 2.0f vs 1.4f for normal items.
    const int64_t brokenSword = CalcSelfRepairCost(10000000LL, 0, 100, ITEM_SHORT_SWORD);
    const int64_t brokenHorse = CalcSelfRepairCost(10000000LL, 0, 100, ITEM_DARK_HORSE_ITEM);
    const int64_t brokenRaven = CalcSelfRepairCost(10000000LL, 0, 100, ITEM_DARK_RAVEN_ITEM);
    CHECK(brokenHorse == brokenRaven);
    CHECK(brokenHorse > brokenSword);

    // Rounding: < 100 keeps units (32.5 -> 32), 100..999 rounds down to 10 (752.5 -> 750), >= 1000 rounds down to 100.
    const int64_t smallCost = CalcSelfRepairCost(16LL, 5, 10, ITEM_SHORT_SWORD);
    CHECK(smallCost == 32);
    const int64_t tensCost = CalcSelfRepairCost(10000LL, 90, 100, ITEM_SHORT_SWORD);
    CHECK(tensCost == 750);
    const int64_t hundredsCost = CalcSelfRepairCost(1000000LL, 10, 100, ITEM_SHORT_SWORD);
    CHECK(hundredsCost >= 1000);
    CHECK(hundredsCost % 100 == 0);

    // ConvertRepairGold branches: hidden -> 0, inventory self-repair (2.5x) vs NPC repair shop (1.0x).
    wchar_t text[128]{};
    g_pNPCShop->Show(false);
    g_pNPCShop->SetRepairShop(false);
    g_pMyInventory->Show(false);
    CHECK(ConvertRepairGold(1000000LL, 50, 100, ITEM_SHORT_SWORD, text) == 0);

    g_pMyInventory->Show(true);
    const int64_t selfGold = ConvertRepairGold(1000000LL, 50, 100, ITEM_SHORT_SWORD, text);
    CHECK(selfGold == CalcSelfRepairCost(1000000LL, 50, 100, ITEM_SHORT_SWORD));

    g_pNPCShop->Show(true);
    g_pNPCShop->SetRepairShop(true);
    const int64_t npcGold = ConvertRepairGold(1000000LL, 50, 100, ITEM_SHORT_SWORD, text);
    CHECK(npcGold > 0);
    CHECK(selfGold > npcGold);

    g_pNPCShop->SetRepairShop(false);
    g_pNPCShop->Show(false);
    g_pMyInventory->Show(false);
}

TEST_CASE("RepairAllGold totals repairable equipment, skips helper and repair-ban items, zeros lucky items [gamelogic][repair]")
{
    Round2Environment::Instance().ResetHeroAndEquipment();

    // Right hand: Kris (damaged).
    ITEM& rightWeapon = CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT];
    rightWeapon.Type = ITEM_KRIS;
    rightWeapon.Level = 9;
    rightWeapon.Durability = 1;
    const WORD maxSwordDur = CalcMaxDurability(&rightWeapon, &ItemAttribute[rightWeapon.Type], rightWeapon.Level);
    REQUIRE(maxSwordDur > 1);

    // Left hand: Bolts (repairable: false -> IsRepairBan == true, skipped).
    ITEM& bolts = CharacterMachine->Equipment[EQUIPMENT_WEAPON_LEFT];
    bolts.Type = ITEM_BOLT;
    bolts.Durability = 1;

    // Helm: Lucky Scale Helm (IsLuckyItemType -> gold zeroed in RepairAllGold).
    ITEM& luckyHelm = CharacterMachine->Equipment[EQUIPMENT_HELM];
    luckyHelm.Type = ITEM_HELM + 62;
    luckyHelm.Durability = 1;

    // Helper slot: Dark Horse (IsRepairedWithAll(EQUIPMENT_HELPER) == false, skipped).
    ITEM& horse = CharacterMachine->Equipment[EQUIPMENT_HELPER];
    horse.Type = ITEM_DARK_HORSE_ITEM;
    horse.Durability = 1;

    g_pNPCShop->Show(true);
    g_pNPCShop->SetRepairShop(true);
    g_pMyInventory->Show(true);
    RepairAllGold();

    wchar_t buf[128]{};
    const int64_t expectedSwordOnly = ConvertRepairGold(ItemValue(&rightWeapon, 2), rightWeapon.Durability,
                                                        maxSwordDur, rightWeapon.Type, buf);
    CHECK(expectedSwordOnly > 0);
    CHECK(AllRepairGold == expectedSwordOnly);

    g_pNPCShop->SetRepairShop(false);
    g_pNPCShop->Show(false);
    g_pMyInventory->Show(false);
    Round2Environment::Instance().ResetHeroAndEquipment();
}

TEST_CASE("CaculateFreeTicketLevel matches Devil Square and Blood Castle bands across all 4 seasons [gamelogic][events][season]")
{
    Round2Environment::Instance().ResetHeroAndEquipment();
    const ClientStateSeasonGuard seasonGuard;

    struct SeasonExpectation
    {
        const char* packetJson;
        int knightLevel;
        BYTE knightDs;
        BYTE dlDs350;
        BYTE knightBc;
        bool classicOverCapZero;
    };

    const std::array<SeasonExpectation, 4> seasons{{
        {R"({"v":2,"season":"s6","isClassic":false})", 400, 5, 5, 6, false},
        {R"({"v":2,"season":"s9","isClassic":false})", 400, 5, 5, 6, false},
        {R"({"v":2,"season":"arena","isClassic":false})", 400, 5, 5, 6, false},
        {R"({"v":2,"season":"classic","isClassic":true})", 350, 3, 3, 5, true},
    }};

    for (const auto& s : seasons)
    {
        CAPTURE(s.packetJson);
        ApplySeasonPacket(s.packetJson);

        Hero->Class = CLASS_KNIGHT;
        CharacterAttribute->Level = s.knightLevel;
        CHECK(CaculateFreeTicketLevel(FREETICKET_TYPE_DEVILSQUARE) == s.knightDs);
        CHECK(CaculateFreeTicketLevel(FREETICKET_TYPE_BLOODCASTLE) == s.knightBc);
        if (s.classicOverCapZero)
        {
            CharacterAttribute->Level = 400;
            CHECK(CaculateFreeTicketLevel(FREETICKET_TYPE_DEVILSQUARE) == 0);
            CHECK(CaculateFreeTicketLevel(FREETICKET_TYPE_BLOODCASTLE) == 0);
        }

        Hero->Class = CLASS_DARK_LORD;
        CharacterAttribute->Level = 350;
        CHECK(CaculateFreeTicketLevel(FREETICKET_TYPE_DEVILSQUARE) == s.dlDs350);
    }

    CHECK(CaculateFreeTicketLevel(FREETICKET_TYPE_KALIMA) == 0);
    Round2Environment::Instance().ResetHeroAndEquipment();
}

// =================================================================================================
// Candidate #8: Engine::Items::TooltipValues timed items, NeedsAllTooltipValues & EN/VI cache invalidation
// =================================================================================================
TEST_CASE("ItemTooltipValues TimeLeft needs all values, formats active/expired timed items and invalidates EN/VI cache [gamelogic][tooltip]")
{
    auto& env = Round2Environment::Instance();
    env.EnsureBuffSystem();
    env.ResetHeroAndEquipment();

    using Data::Items::TooltipCondition;
    using Data::Items::TooltipValue;
    using namespace Engine::Items::TooltipValues;

    CHECK(NeedsAllTooltipValues(TooltipValue::TimeLeft));
    TooltipCondition timeCond;
    timeCond.kind = TooltipCondition::Kind::Value;
    timeCond.value = TooltipValue::TimeLeft;
    CHECK(NeedsAllTooltipValues(std::vector<TooltipCondition>{timeCond}));

    // Active timed item computes positive minutesLeft and expireDate in All scope, but Basics leaves them zeroed.
    ITEM activeTimed{};
    activeTimed.Type = ITEM_SHORT_SWORD;
    activeTimed.bPeriodItem = true;
    activeTimed.bExpiredPeriod = false;
    activeTimed.lExpireTime = static_cast<long>(std::time(nullptr) + 26 * 3600 + 300);

    const ItemTooltipValues allValues = ComputeItemTooltipValues(activeTimed, TooltipValueScope::All);
    CHECK(allValues.timed);
    CHECK_FALSE(allValues.expired);
    CHECK(allValues.minutesLeft >= 1560u);
    CHECK(allValues.expireDate[0] != L'\0');

    const ItemTooltipValues basicValues = ComputeItemTooltipValues(activeTimed, TooltipValueScope::Basics);
    CHECK(basicValues.timed);
    CHECK(basicValues.minutesLeft == 0u);
    CHECK(basicValues.expireDate[0] == L'\0');

    // Expired timed item marks expired == true and clears minutesLeft / expireDate.
    ITEM expiredTimed = activeTimed;
    expiredTimed.bExpiredPeriod = true;
    const ItemTooltipValues expiredValues = ComputeItemTooltipValues(expiredTimed, TooltipValueScope::All);
    CHECK(expiredValues.timed);
    CHECK(expiredValues.expired);
    CHECK(expiredValues.minutesLeft == 0u);
    CHECK(expiredValues.expireDate[0] == L'\0');

    // TimeLeft cache must invalidate on both locale change (en <-> vi) and minute count change.
    ItemTooltipValues timedDisplay;
    timedDisplay.minutesLeft = 1505; // 1 Day 1 Hour 5 Minute
    {
        const UiLocaleGuard locale("en");
        const std::wstring enText = GetItemTooltipText(timedDisplay, TooltipValue::TimeLeft);
        CHECK(enText.find(I18N::Game::Day) != std::wstring::npos);
        CHECK(enText.find(I18N::Game::Hour) != std::wstring::npos);
        CHECK(enText.find(I18N::Game::Minute) != std::wstring::npos);
        const std::optional<std::string> enUtf8 = GetItemTooltipText(timedDisplay, "timeLeft");
        REQUIRE(enUtf8.has_value());
        CHECK(*enUtf8 == Core::Text::ToUtf8(enText.c_str()));

        I18N::SetLocale("vi");
        const std::wstring viText = GetItemTooltipText(timedDisplay, TooltipValue::TimeLeft);
        CHECK(viText != enText);
        CHECK(viText.find(I18N::Game::Day) != std::wstring::npos);
        CHECK(viText.find(I18N::Game::Minute) != std::wstring::npos);

        // Minute change to 0 switches from Day/Hour/Minute to LessThan1Minutes cleanly.
        timedDisplay.minutesLeft = 0;
        const std::wstring underMinVi = GetItemTooltipText(timedDisplay, TooltipValue::TimeLeft);
        CHECK(underMinVi == I18N::Game::LessThan1Minutes);

        I18N::SetLocale("en");
        const std::wstring underMinEn = GetItemTooltipText(timedDisplay, TooltipValue::TimeLeft);
        CHECK(underMinEn == I18N::Game::LessThan1Minutes);
        CHECK(underMinEn != underMinVi);
    }

    // Without g_BuffSystem, TimeLeft text helpers return empty cleanly without dereferencing null.
    struct BuffSystemNullGuard
    {
        BuffStateSystemPtr saved = std::move(g_BuffSystem);
        ~BuffSystemNullGuard() { g_BuffSystem = std::move(saved); }
    } noBuff;
    CHECK(g_BuffSystem == nullptr);
    CHECK(std::wstring(GetItemTooltipText(timedDisplay, TooltipValue::TimeLeft)).empty());
    CHECK(GetItemTooltipText(timedDisplay, "timeLeft") == std::optional<std::string>(std::string()));
    CHECK(std::wstring(GetItemTooltipText(timedDisplay, TooltipValue::AddOptionDuration)).empty());
}

// =================================================================================================
// Candidate #10: WSclient packet handlers (0x88, C2 D2 16, ReceivePeriodItemList, C2 F5 51 dispatch)
// =================================================================================================
TEST_CASE("WSclient ReceiveMixPreview and 0x88 dispatch gate visibility and short packets [gamelogic][network][mix]")
{
    Round2Environment::Instance();
    struct MixCleanupGuard
    {
        ~MixCleanupGuard()
        {
            g_pMixInventory->DeleteAllItems();
            g_pMixInventory->Show(false);
            g_MixRecipeMgr.ResetMixItemInventory();
            g_MixRecipeMgr.ClearCheckRecipeResult();
        }
    } cleanup;

    // Short packet is ignored without modifying mix state.
    const std::array<BYTE, 11> tooShort{0xC1, 11, 0x88, 6, 77, 0, 0, 0, 1, 2, 3};
    ReceiveMixPreview(tooShort);
    CHECK_FALSE(g_MixRecipeMgr.GetServerPreview().has_value());

    // Place Fruit crafting ingredients (Jewel of Chaos 12/15 + Jewel of Creation 14/22, Mix ID 6).
    g_MixRecipeMgr.SetMixType(SEASON3A::MIXTYPE_GOBLIN_NORMAL);
    const auto chaosBytes = MakeExtendedItemPacket(12, 15, 0, 1);
    const auto creationBytes = MakeExtendedItemPacket(14, 22, 0, 1);
    REQUIRE(g_pMixInventory->InsertItem(0, chaosBytes));
    REQUIRE(g_pMixInventory->InsertItem(1, creationBytes));

    // Ignored when mix window is hidden.
    g_pMixInventory->Show(false);
    const std::array<BYTE, 12> previewPkt{0xC1, 12, 0x88, 6, 77, 0, 0, 0, 0x40, 0xE2, 0x01, 0x00}; // price = 123456
    ReceiveMixPreview(previewPkt);
    CHECK_FALSE(g_MixRecipeMgr.GetServerPreview().has_value());

    // Visible mix window records preview when packet arrives via ReceiveMixPreview and ProcessPacketCallback.
    g_pMixInventory->Show(true);
    ReceiveMixPreview(previewPkt);
    REQUIRE(g_MixRecipeMgr.IsReadyToMix() == TRUE);
    REQUIRE(g_MixRecipeMgr.GetCurMixID() == 6);
    const auto serverPreview = g_MixRecipeMgr.GetServerPreview();
    REQUIRE(serverPreview.has_value());
    CHECK(serverPreview->successRate == 77);
    CHECK(serverPreview->price == 123456u);
    CHECK(g_MixRecipeMgr.GetSuccessRate() == 77);
    CHECK(g_MixRecipeMgr.GetReqiredZen() == 123456);

    LoopbackGameConnection conn;
    const std::array<BYTE, 12> previewPkt2{0xC1, 12, 0x88, 6, 88, 0, 0, 0, 0x10, 0x27, 0x00, 0x00}; // price = 10000
    DispatchViaCallback(SocketClient->GetId(), previewPkt2);
    CHECK(g_MixRecipeMgr.GetSuccessRate() == 88);
    CHECK(g_MixRecipeMgr.GetReqiredZen() == 10000);
}

TEST_CASE("WSclient C2 D2 16 ReceiveIGS_Prices waits for all parts, updates prices and sends ack [gamelogic][network][cashshop]")
{
    LoopbackGameConnection conn;
    g_InGameShopSystem->Initalize();

    CShopPackage pkg{};
    pkg.PackageProductSeq = 42;
    pkg.Price = 100;
    pkg.CashType = 508;
    constexpr std::wstring_view unit = L"W Coin(C)";
    std::copy(unit.begin(), unit.end(), pkg.PricUnitName);

    const int initialRev = g_InGameShopSystem->GetPriceListRevision();
    const auto beforeSize = conn.DrainServerReceived();
    CHECK(g_InGameShopSystem->GetShownPrice(pkg).cashType == 508);

    // Partial part 1 of 2 does not bump revision, change shown price or transmit confirmation.
    const std::array<std::array<std::int32_t, 4>, 1> entry0{{{41, 0, 222, 508}}};
    const auto part1 = MakeIgsPricesPacket(77, 2, 0, entry0);
    DispatchViaCallback(SocketClient->GetId(), part1);
    CHECK(g_InGameShopSystem->GetPriceListRevision() == initialRev);
    CHECK(g_InGameShopSystem->GetShownPrice(pkg).cashType == 508);
    CHECK(conn.DrainServerReceived() == beforeSize);

    // Final part 2 of 2 updates package 42's price and coin type, bumps revision and sends ack over socket.
    const std::array<std::array<std::int32_t, 4>, 1> entry1{{{42, 0, 777, 509}}};
    const auto part2 = MakeIgsPricesPacket(77, 2, 1, entry1);
    DispatchViaCallback(SocketClient->GetId(), part2);

    CHECK(g_InGameShopSystem->GetPriceListRevision() == initialRev + 1);
    const auto shown = g_InGameShopSystem->GetShownPrice(pkg);
    CHECK(shown.cashType == 509);
    CHECK(shown.text == L"777 W Coin(P)");
    CHECK(conn.WaitForOutboundGrowth(beforeSize));

    // Malformed / short C2 D2 16 packet is safely ignored.
    const std::vector<BYTE> badMsg{0xC2, 0x00, 0x0A, 0xD2, 0x16, 1, 0, 0, 0, 1};
    DispatchViaCallback(SocketClient->GetId(), badMsg);
    CHECK(g_InGameShopSystem->GetPriceListRevision() == initialRev + 1);

    g_InGameShopSystem->Initalize();
}

TEST_CASE("WSclient ReceivePeriodItemList and C1 D2 12 update equipment and inventory expiration [gamelogic][network]")
{
    Round2Environment::Instance().ResetHeroAndEquipment();
    struct InventoryCleanupGuard
    {
        ~InventoryCleanupGuard()
        {
            g_pMyInventory->GetInventoryCtrl()->RemoveAllItems();
            Round2Environment::Instance().ResetHeroAndEquipment();
        }
    } cleanup;

    // Equipment slot < MAX_EQUIPMENT_INDEX (slot 0) sets expiration directly on CharacterMachine->Equipment[0].
    PMSG_PERIODITEMEX_ITEMLIST equipPkt{};
    equipPkt.h.m_Header.Code = 0xC1;
    equipPkt.h.m_Header.Size = sizeof(equipPkt);
    equipPkt.h.m_Header.HeadCode = 0xD2;
    equipPkt.h.m_bySubCode = 0x12;
    equipPkt.wItemSlotIndex = EQUIPMENT_WEAPON_RIGHT;
    equipPkt.lExpireDate = 1790000100;
    CHECK(ReceivePeriodItemList(reinterpret_cast<const BYTE*>(&equipPkt)));
    CHECK(CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT].bPeriodItem);
    CHECK_FALSE(CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT].bExpiredPeriod);
    CHECK(CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT].lExpireTime == 1790000100L);

    // Main inventory slot >= MAX_EQUIPMENT_INDEX returns false when slot is empty.
    PMSG_PERIODITEMEX_ITEMLIST bagPkt = equipPkt;
    bagPkt.wItemSlotIndex = MAX_EQUIPMENT_INDEX;
    bagPkt.lExpireDate = 1795551234;
    CHECK_FALSE(ReceivePeriodItemList(reinterpret_cast<const BYTE*>(&bagPkt)));

    // Populate main inventory slot 12 (1x1 Jewel of Bless) and dispatch C1 D2 12 through ProcessPacketCallback.
    REQUIRE(g_pMyInventory->InsertItem(MAX_EQUIPMENT_INDEX, MakeExtendedItemPacket(14, 13, 0, 1)));
    ITEM* bagItem = g_pMyInventory->FindItem(MAX_EQUIPMENT_INDEX);
    REQUIRE(bagItem != nullptr);

    LoopbackGameConnection conn;
    const auto* rawBytes = reinterpret_cast<const BYTE*>(&bagPkt);
    DispatchViaCallback(SocketClient->GetId(), std::span<const BYTE>(rawBytes, sizeof(bagPkt)));
    CHECK(bagItem->bPeriodItem);
    CHECK_FALSE(bagItem->bExpiredPeriod);
    CHECK(bagItem->lExpireTime == 1795551234L);
}

TEST_CASE("WSclient C2 F5 51 stack limits dispatch updates rules, shows notice and guards foreign connections [gamelogic][network]")
{
    LoopbackGameConnection conn;
    struct LimitsCleanupGuard
    {
        ~LimitsCleanupGuard()
        {
            GameLogic::Items::StackLimits().Reset();
            while (mu::ui::window::g_pGenericConfirmDialog->IsVisible())
            {
                if (!mu::ui::window::g_pGenericConfirmDialog->Answer("", true))
                {
                    break;
                }
            }
        }
    } cleanup;

    GameLogic::Items::StackLimits().Reset();
    while (mu::ui::window::g_pGenericConfirmDialog->IsVisible())
    {
        if (!mu::ui::window::g_pGenericConfirmDialog->Answer("", true))
        {
            break;
        }
    }

    const auto validPkt = MakeStackLimitsPacket(R"({"enabled":true,"coinType":"WCoinC","balance":500,"message":"Stack limit raised","kinds":[{"key":"jewels","name":"Jewels","unlocked":true,"limit":100,"price":200,"items":["14:13-14"]}]})");
    DispatchViaCallback(SocketClient->GetId(), validPkt);
    CHECK(GameLogic::Items::StackLimits().LimitFor(ITEM_JEWEL_OF_BLESS) == 100);
    CHECK(mu::ui::window::g_pGenericConfirmDialog->IsVisible());

    // Clear the dialog shown by message before dispatching malformed JSON and mismatched connection handle.
    REQUIRE(mu::ui::window::g_pGenericConfirmDialog->Answer("", true));
    CHECK_FALSE(mu::ui::window::g_pGenericConfirmDialog->IsVisible());
    const auto malformedPkt = MakeStackLimitsPacket(R"({"enabled":true,"kinds":[)");
    DispatchViaCallback(SocketClient->GetId(), malformedPkt);
    CHECK(GameLogic::Items::StackLimits().LimitFor(ITEM_JEWEL_OF_BLESS) == 100);
    CHECK_FALSE(mu::ui::window::g_pGenericConfirmDialog->IsVisible());

    // Foreign connection handle or undersized buffer must be ignored safely.
    const auto turnOffPkt = MakeStackLimitsPacket(R"({"enabled":false})");
    DispatchViaCallback(SocketClient->GetId() + 999, turnOffPkt);
    CHECK(GameLogic::Items::StackLimits().LimitFor(ITEM_JEWEL_OF_BLESS) == 100);

    const std::array<BYTE, 2> tiny{0xC1, 0x02};
    DispatchViaCallback(SocketClient->GetId(), tiny);
    CHECK(GameLogic::Items::StackLimits().LimitFor(ITEM_JEWEL_OF_BLESS) == 100);
}
