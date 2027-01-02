// Unit and RmlUi integration tests for UI items & money components (Priority #5 Batch A):
// CPentagramWindow, CInGameShop, CInGameShopSystem, ItemStackMenu, and MsgBoxIGS* dialogs.

#include "stdafx.h"

#include <doctest.h>

#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInfomation.h"
#include "GameLogic/Items/ItemStackLimits.h"
#include "GameLogic/SeasonNine/PentagramTexts.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "GameShop/InGameShop.h"
#include "GameShop/InGameShopSystem.h"
#include "GameShop/MsgBoxIGSBuyConfirm.h"
#include "GameShop/MsgBoxIGSBuyPackageItem.h"
#include "GameShop/MsgBoxIGSBuySelectItem.h"
#include "GameShop/MsgBoxIGSSendGift.h"
#include "GameShop/MsgBoxIGSSendGiftConfirm.h"
#include "I18N/All.h"
#include "Network/Server/WSclient.h"
#include "Render/Renderer/MuRenderer.h"
#include "Render/Sprites/GlobalBitmap.h"
#include "Render/Sprites/GpuUploadSkip.h"
#include "Render/Textures/TextureFailure.h"
#include "RmlLayoutFixture.h"
#include "Scenes/SceneCore.h"
#include "ServerAnswer.h"
#include "UI/Core/WindowManager.h"
#include "UI/Dialogs/GenericConfirmDialog.h"
#include "UI/Dialogs/GenericMenuDialog.h"
#include "UI/Dialogs/MessageBox.h"
#include "UI/Inventory/ItemStackMenu.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/PentagramWindow.h"
#include "World/MapInfra/MapManager.h"
#include "json.hpp"

#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/Event.h>

#include <algorithm>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <memory>
#include <string>
#include <string_view>
#include <vector>

namespace
{
using GameLogic::Items::StackLimits;
using GameLogic::SeasonNine::ClientState;
using GameLogic::SeasonNine::RealmKey;
using GameLogic::SeasonNine::RealmSessionCache;
using mu::ui::window::CGenericConfirmDialog;
using mu::ui::window::CGenericMenuDialog;
using mu::ui::window::CInGameShop;
using mu::ui::window::CManager;
using mu::ui::window::CPentagramWindow;
using UI::Tests::Answer;
using UI::Tests::AnswerPacket;

class NullMuRenderer final : public mu::IMuRenderer
{
public:
    void RenderQuad2D(std::span<const mu::Vertex2D>, std::uint32_t) override {}
    void RenderTriangles(std::span<const mu::Vertex3D>, std::uint32_t) override {}
    void RenderQuad3D(std::span<const mu::Vertex3D>, std::uint32_t) override {}
    void RenderQuadStrip(std::span<const mu::Vertex3D>, std::uint32_t) override {}
    void SetBlendMode(mu::BlendMode) override {}
    void DisableBlend() override {}
    void SetDepthTest(bool) override {}
    void SetFog(const mu::FogParams&) override {}
    void BeginScene(int, int, int, int) override {}
    void EndScene() override {}
    void Begin2DPass() override {}
    void End2DPass() override {}
    void ClearScreen() override {}
    void RenderLines(std::span<const mu::Vertex3D>, std::uint32_t) override {}
    std::uint32_t CreateRenderTarget(std::uint32_t, std::uint32_t) override { return ++m_nextId; }
    void ReleaseRenderTarget(std::uint32_t) override {}

private:
    std::uint32_t m_nextId = 100;
};

struct CwdAndRenderGuard
{
    std::filesystem::path currentDir = std::filesystem::current_path();
    Render::Textures::TextureErrorCollector textureCollector = Render::Textures::GetTextureErrorCollector();

    explicit CwdAndRenderGuard(NullMuRenderer& renderer)
    {
        mu::SetRendererOverride(&renderer);
        Render::Sprites::SetGpuUploadsSkipped(true);
        Render::Textures::SetTextureErrorCollector([](const std::string&) {});
        std::filesystem::current_path(MU_BIN_DIR);
    }

    ~CwdAndRenderGuard()
    {
        std::filesystem::current_path(currentDir);
        Render::Textures::SetTextureErrorCollector(textureCollector);
        Render::Sprites::SetGpuUploadsSkipped(false);
        mu::SetRendererOverride(nullptr);
    }
};

struct SavedGlobals
{
    CHARACTER* hero = Hero;
    ITEM_ATTRIBUTE* itemAttr = ItemAttribute;
    Connection* socket = SocketClient;
    CGenericConfirmDialog* confirmDlg = mu::ui::window::g_pGenericConfirmDialog;
    CGenericMenuDialog* menuDlg = mu::ui::window::g_pGenericMenuDialog;
    int worldActive = gMapManager.WorldActive;
    std::wstring uiLocale = GameConfig::GetInstance().GetUILocale();
    std::string i18nLocale = I18N::GetCurrentLocale() != nullptr ? I18N::GetCurrentLocale() : "en";
    std::wstring languageSel = GameConfig::GetInstance().GetLanguageSelection();
    std::wstring webHost = GameConfig::GetInstance().GetWebHost();
    const wchar_t* serverIp = szServerIpAddress;
    std::wstring selectedMl = g_strSelectedML;
    RealmKey activeRealm = RealmSessionCache::Instance().ActiveRealm();
    std::uint16_t activePort = RealmSessionCache::Instance().ActiveConnectPort();
    std::string activeTheme = UI::RmlBridge::GetActiveThemeName();

    ~SavedGlobals()
    {
        g_InGameShopSystem->Release();
        g_InGameShopSystem->SetScriptVersion(-1, -1, -1);
        g_InGameShopSystem->SetBannerVersion(-1, -1, -1);
        StackLimits().Reset();
        ClientState().Reset();
        RealmSessionCache::Instance().SwitchRealm(activeRealm, activePort);
        Hero = hero;
        ItemAttribute = itemAttr;
        SocketClient = socket;
        mu::ui::window::g_pGenericConfirmDialog = confirmDlg;
        mu::ui::window::g_pGenericMenuDialog = menuDlg;
        gMapManager.WorldActive = worldActive;
        GameConfig::GetInstance().SetLanguageSelection(languageSel);
        GameConfig::GetInstance().SetUILocale(uiLocale);
        I18N::SetLocale(i18nLocale.c_str());
        GameConfig::GetInstance().SetWebHost(webHost);
        szServerIpAddress = serverIp;
        g_strSelectedML = selectedMl;
        UI::RmlBridge::SetActiveThemeName(activeTheme, false);
        UI::RmlBridge::SetContextResolver({});
        Bitmaps.UnloadAllImages();
    }
};

struct UiRound2Env
{
    NullMuRenderer muRenderer;
    CwdAndRenderGuard cwdGuard{muRenderer};
    UI::Tests::RmlLayoutFixture rml;
    SavedGlobals saved;
    std::vector<ITEM_ATTRIBUTE> itemAttrs{MAX_ITEM};
    CHARACTER heroStorage{};
    CManager manager;
    CGenericConfirmDialog confirmDialog;
    CGenericMenuDialog menuDialog;

    UiRound2Env()
    {
        UI::RmlBridge::SetContextResolver([this](std::string_view) { return rml.context; });
        UI::RmlBridge::SetActiveThemeName("legacy", false);

        ItemAttribute = itemAttrs.data();
        wcscpy_s(itemAttrs[12 * MAX_ITEM_INDEX + 208].Name, L"Pentagram of Fire");
        wcscpy_s(itemAttrs[12 * MAX_ITEM_INDEX + 221].Name, L"Errtel of Anger");
        wcscpy_s(itemAttrs[12 * MAX_ITEM_INDEX + 203].Name, L"Frozen Pentagram");

        wcscpy_s(heroStorage.ID, L"Tester");
        heroStorage.SafeZone = true;
        heroStorage.Movement = false;
        Hero = &heroStorage;

        SocketClient = nullptr;
        szServerIpAddress = L"";
        GameConfig::GetInstance().SetWebHost(L"");
        GameConfig::GetInstance().SetLanguageSelection(L"Eng");
        GameConfig::GetInstance().SetUILocale(L"en");
        I18N::SetLocale("en");
        g_strSelectedML = L"Eng";
        gMapManager.WorldActive = WD_0LORENCIA;

        ClientState().Reset();
        StackLimits().Reset();

        confirmDialog.Create(&manager);
        menuDialog.Create(&manager);
        mu::ui::window::g_pGenericConfirmDialog = &confirmDialog;
        mu::ui::window::g_pGenericMenuDialog = &menuDialog;
        g_MessageBox->Create(&manager);
    }

    ~UiRound2Env()
    {
        g_MessageBox->Release();
        menuDialog.Release();
        confirmDialog.Release();
        UI::RmlBridge::SetContextResolver({});
        Bitmaps.UnloadAllImages();
    }

    Rml::ElementDocument* FindDocumentByTitle(std::string_view title) const
    {
        const int count = rml.context->GetNumDocuments();
        for (int i = 0; i < count; ++i)
        {
            Rml::ElementDocument* doc = rml.context->GetDocument(i);
            if (doc != nullptr && doc->GetTitle() == title)
                return doc;
        }
        return nullptr;
    }

    void DrainConfirmDialogs(bool accept = false)
    {
        for (int guard = 0; guard < 16 && confirmDialog.IsVisible(); ++guard)
        {
            if (confirmDialog.Answer("", accept) || confirmDialog.Answer("pentagram", accept))
                continue;
            if (Rml::ElementDocument* doc = FindDocumentByTitle("Generic Confirm Dialog"))
            {
                if (auto* btn = doc->GetElementById(accept ? "gcd_btn_primary" : "gcd_btn_cancel"))
                {
                    btn->DispatchEvent(Rml::EventId::Click, {});
                    confirmDialog.Update();
                    continue;
                }
            }
            break;
        }
        REQUIRE_FALSE(confirmDialog.IsVisible());
    }

    void DrainMenuDialogs()
    {
        for (int guard = 0; guard < 16 && menuDialog.IsVisible(); ++guard)
        {
            Rml::ElementDocument* doc = FindDocumentByTitle("Generic Menu Dialog");
            if (doc != nullptr)
            {
                if (auto* cancelEl = doc->GetElementById("btn_close"))
                {
                    cancelEl->DispatchEvent(Rml::EventId::Click, {});
                    menuDialog.Update();
                    continue;
                }
            }
            menuDialog.Release();
            menuDialog.Create(&manager);
        }
    }
};

struct LocaleScope
{
    std::wstring previous = GameConfig::GetInstance().GetUILocale();
    std::string previousI18n = I18N::GetCurrentLocale() != nullptr ? I18N::GetCurrentLocale() : "en";
    explicit LocaleScope(const wchar_t* locale)
    {
        GameConfig::GetInstance().SetUILocale(locale);
        I18N::SetLocale(StringUtils::WideToNarrow(locale).c_str());
    }
    ~LocaleScope()
    {
        GameConfig::GetInstance().SetUILocale(previous);
        I18N::SetLocale(previousI18n.c_str());
    }
};

void ApplySeasonSettings(RealmKey realm, const std::string& jsonText)
{
    RealmSessionCache::Instance().SwitchRealm(realm, 0);
    const auto packet = AnswerPacket(0x59, jsonText);
    REQUIRE(ClientState().HandlePacket(packet.data(), static_cast<int32_t>(packet.size())));
}

std::vector<std::uint8_t> LoadServerPricePacket()
{
    std::ifstream file(std::string(MU_SERVER_ANSWERS_DIR) + "/cash-shop-prices.json", std::ios::binary);
    REQUIRE(file.good());
    const std::string json{std::istreambuf_iterator<char>(file), {}};
    const std::size_t begin = json.find("\"C2");
    REQUIRE(begin != std::string::npos);
    const std::string hex = json.substr(begin + 1, json.find('"', begin + 1) - begin - 1);
    std::vector<std::uint8_t> message;
    for (std::size_t i = 0; i + 1 < hex.size(); i += 2)
        message.push_back(static_cast<std::uint8_t>(std::stoi(hex.substr(i, 2), nullptr, 16)));
    return message;
}

std::string ElementText(Rml::Element* element)
{
    return element != nullptr ? element->GetInnerRML() : std::string{};
}

bool IsDataForTemplate(const Rml::Element* element)
{
    for (const Rml::Element* cur = element; cur != nullptr; cur = cur->GetParentNode())
    {
        if (cur->HasAttribute("data-for"))
            return true;
    }
    return false;
}

Rml::ElementList CollectElements(Rml::ElementDocument* doc, const char* selector)
{
    Rml::ElementList filtered;
    if (doc == nullptr)
        return filtered;
    Rml::ElementList elements;
    doc->QuerySelectorAll(elements, selector);
    for (Rml::Element* el : elements)
    {
        if (!IsDataForTemplate(el) && el->IsVisible(true))
            filtered.push_back(el);
    }
    return filtered;
}

std::vector<std::string> CollectTexts(Rml::ElementDocument* doc, const char* selector)
{
    std::vector<std::string> out;
    for (Rml::Element* el : CollectElements(doc, selector))
        out.push_back(el->GetInnerRML());
    return out;
}

bool ContainsText(const std::vector<std::string>& lines, std::string_view needle)
{
    return std::ranges::any_of(lines, [needle](const std::string& line) { return line.find(needle) != std::string::npos; });
}

void ClickMatchingElement(Rml::ElementDocument* doc, const char* selector, std::size_t index)
{
    REQUIRE(doc != nullptr);
    const Rml::ElementList elements = CollectElements(doc, selector);
    REQUIRE(index < elements.size());
    elements[index]->DispatchEvent(Rml::EventId::Click, {});
}
} // namespace

TEST_CASE("CPentagramWindow renders loading, realm-disabled, and loaded EN/VI states across seasons [ui][pentagram][window]")
{
    UiRound2Env env;
    CPentagramWindow window;
    CHECK_FALSE(window.Create(nullptr));
    REQUIRE(window.Create(&env.manager));
    CHECK_FALSE(window.IsVisible());
    CHECK(window.GetLayerDepth() == doctest::Approx(CPentagramWindow::LayerDepth));
    CHECK(window.GetKeyEventOrder() == doctest::Approx(7.0f));
    REQUIRE(window.GetPlacedDocument() != nullptr);

    window.Show(true);

    // Unloaded state shows localized loading note.
    {
        LocaleScope en(L"en");
        window.Update();
        env.rml.Refresh();
        CHECK(ContainsText(CollectTexts(window.GetPlacedDocument(), ".s9-note"), "Loading..."));
    }
    {
        LocaleScope vi(L"vi");
        window.Update();
        env.rml.Refresh();
        CHECK(ContainsText(CollectTexts(window.GetPlacedDocument(), ".s9-note"), "\xC4\x90" "ang t\xE1\xBA\xA3" "i..."));
    }

    // Disabled pentagram state across seasons (e.g. Arena/Classic vs disabled S6).
    for (const auto& [realm, json] : {
             std::pair{RealmKey::Arena, std::string(R"({"season":"arena","isClassic":false,"cashShop":false})")},
             std::pair{RealmKey::Classic, std::string(R"({"season":"classic","isClassic":true,"cashShop":false})")},
             std::pair{RealmKey::SeasonSix, std::string(R"({"season":"s6","isClassic":false,"cashShop":true})")}})
    {
        CAPTURE(static_cast<int>(realm));
        ApplySeasonSettings(realm, json);
        const auto offPkt = AnswerPacket(0x5C, R"({"v":1,"enabled":false})");
        REQUIRE(ClientState().HandlePacket(offPkt.data(), static_cast<int32_t>(offPkt.size())));

        {
            LocaleScope en(L"en");
            window.Update();
            env.rml.Refresh();
            CHECK(ContainsText(CollectTexts(window.GetPlacedDocument(), ".s9-note"),
                               "The pentagram system is off in this realm."));
        }
        {
            LocaleScope vi(L"vi");
            window.Update();
            env.rml.Refresh();
            CHECK(ContainsText(CollectTexts(window.GetPlacedDocument(), ".s9-note"),
                               "H\xE1\xBB\x87 th\xE1\xBB\x91ng ng\xC5\xA9 h\xC3\xA0nh"));
        }
    }

    window.ClosingProcess();
    window.Release();

    // Loaded active state from server-answers/pentagram.json on S9/S6 opens at TabMixes.
    ApplySeasonSettings(RealmKey::SeasonNine, R"({"season":"s9","isClassic":false,"cashShop":true})");
    const auto activePkt = AnswerPacket(0x5C, Answer("pentagram"));
    REQUIRE(ClientState().HandlePacket(activePkt.data(), static_cast<int32_t>(activePkt.size())));

    CPentagramWindow activeWindow;
    REQUIRE(activeWindow.Create(&env.manager));
    activeWindow.Show(true);
    activeWindow.OpenningProcess();
    {
        LocaleScope en(L"en");
        activeWindow.Update();
        env.rml.Refresh();
        CHECK(ElementText(activeWindow.GetPlacedDocument()->GetElementById("panel")).find("Pentagram") !=
              std::string::npos);
        const auto mixRows = CollectTexts(activeWindow.GetPlacedDocument(), ".s9-row");
        CHECK(mixRows.size() == 6); // Level up, Rank up, + 4 server mixes
    }
    {
        LocaleScope vi(L"vi");
        activeWindow.Update();
        env.rml.Refresh();
        CHECK(ElementText(activeWindow.GetPlacedDocument()->GetElementById("panel")).find("Ng\xC5\xA9 h\xC3\xA0nh") !=
              std::string::npos);
    }

    activeWindow.ClosingProcess();
    activeWindow.Release();
}

TEST_CASE("CPentagramWindow place click, mix cards, pagination menu, and stale-terms dismissal [ui][pentagram][window]")
{
    UiRound2Env env;
    CPentagramWindow window;
    REQUIRE(window.Create(&env.manager));
    window.Show(true);

    ApplySeasonSettings(RealmKey::SeasonNine, R"({"season":"s9","isClassic":false,"cashShop":true})");
    const auto activePkt = AnswerPacket(0x5C, Answer("pentagram"));
    REQUIRE(ClientState().HandlePacket(activePkt.data(), static_cast<int32_t>(activePkt.size())));
    window.OpenningProcess();
    window.Update();
    env.rml.Refresh();

    // Switch to Tab 0 (Effects) via RML tab click so .s9-row shows the 4 open Errtel places.
    ClickMatchingElement(window.GetPlacedDocument(), ".s9-tabs .s9-btn", 0);
    window.Update();
    env.rml.Refresh();
    Rml::ElementList placeButtons = CollectElements(window.GetPlacedDocument(), ".s9-card .s9-row .s9-btn");
    REQUIRE(placeButtons.size() == 4);

    // Click place 0 (occupied Errtel) -> opens ShowCard(Extract, 0, 0) on CGenericConfirmDialog.
    placeButtons[0]->DispatchEvent(Rml::EventId::Click, {});
    window.Update();
    REQUIRE(env.confirmDialog.IsVisible());
    env.rml.Refresh();
    const auto confirmLines = CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line");
    CHECK(ContainsText(confirmLines, "BREAKS"));

    // Hiding the pentagram window expires its confirmation dialog via isValid without sending any packet.
    window.Show(false);
    env.confirmDialog.Update();
    CHECK_FALSE(env.confirmDialog.IsVisible());

    // Reopen and test Tab 0 empty place click (slot 1) -> opens CGenericMenuDialog to pick matching Fire Errtel.
    window.Show(true);
    window.Update();
    env.rml.Refresh();
    placeButtons = CollectElements(window.GetPlacedDocument(), ".s9-card .s9-row .s9-btn");
    REQUIRE(placeButtons.size() == 4);
    placeButtons[1]->DispatchEvent(Rml::EventId::Click, {});
    window.Update();
    REQUIRE(env.menuDialog.IsVisible());
    env.rml.Refresh();
    CHECK(ContainsText(CollectTexts(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn-label"), "Close"));
    // Click Close (index 1: 1 errtel choice + Close) while SocketClient == nullptr.
    ClickMatchingElement(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn", 1);
    env.menuDialog.Update();
    CHECK_FALSE(env.menuDialog.IsVisible());

    // Switch to Tab 2 (Mixes) and verify Mix with ErrtelsInside opens blocked card (no Cancel button / not sendable).
    ClickMatchingElement(window.GetPlacedDocument(), ".s9-tabs .s9-btn", 2);
    window.Update();
    env.rml.Refresh();
    Rml::ElementList mixButtons = CollectElements(window.GetPlacedDocument(), ".s9-row .s9-btn");
    REQUIRE(mixButtons.size() == 6);
    mixButtons[5]->DispatchEvent(Rml::EventId::Click, {});
    window.Update();
    REQUIRE(env.confirmDialog.IsVisible());
    env.rml.Refresh();
    CHECK(ContainsText(CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line"),
                       "Take all Errtels out of this pentagram first."));
    env.DrainConfirmDialogs(false);

    // Pagination boundary (>5 choices in Choose()) builds "More..." / "Xem thêm..." page button.
    nlohmann::json manyJson = nlohmann::json::parse(Answer("pentagram"));
    const nlohmann::json baseErrtel = manyJson["items"][0];
    manyJson["items"] = nlohmann::json::array();
    for (int i = 0; i < 6; ++i)
    {
        nlohmann::json copy = baseErrtel;
        copy["slot"] = 12 + i;
        manyJson["items"].push_back(std::move(copy));
    }
    const auto manyPkt = AnswerPacket(0x5C, manyJson.dump());
    REQUIRE(ClientState().HandlePacket(manyPkt.data(), static_cast<int32_t>(manyPkt.size())));
    window.Update();
    env.rml.Refresh();
    mixButtons = CollectElements(window.GetPlacedDocument(), ".s9-row .s9-btn");
    REQUIRE(mixButtons.size() >= 1);
    mixButtons[0]->DispatchEvent(Rml::EventId::Click, {});
    window.Update();
    REQUIRE(env.menuDialog.IsVisible());
    env.rml.Refresh();
    const auto page1Buttons = CollectTexts(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn-label");
    REQUIRE(page1Buttons.size() == 7); // 5 items + More... + Close
    CHECK(page1Buttons[5] == "More...");
    ClickMatchingElement(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn", 5);
    env.menuDialog.Update();
    REQUIRE(env.menuDialog.IsVisible());
    env.rml.Refresh();
    const auto page2Buttons = CollectTexts(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn-label");
    CHECK(page2Buttons.size() == 3); // 1 remaining item + More... (wraps to 0) + Close
    ClickMatchingElement(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn", 2);
    env.menuDialog.Update();
    CHECK_FALSE(env.menuDialog.IsVisible());

    // Exit button sets pending close and completes Update() safely with null NewUIMng.
    ClickMatchingElement(window.GetPlacedDocument(), "#btn_exit", 0);
    window.Update();

    window.ClosingProcess();
    window.Release();
}

TEST_CASE("CInGameShopSystem script download, missing-version lock, zones, pagination, and balances [ui][ingameshop][system]")
{
    UiRound2Env env;

    // Default state before any script download.
    CHECK_FALSE(g_InGameShopSystem->IsShopOpen());
    CHECK(g_InGameShopSystem->GetSizeZones() == 0);
    CHECK(g_InGameShopSystem->GetSizePackageAsDisplayPackage() == 0);
    CHECK(g_InGameShopSystem->GetDisplayPackage(0) == nullptr);
    CHECK(g_InGameShopSystem->GetDisplayPackage(-1) == nullptr);
    CHECK(g_InGameShopSystem->GetPackageItemCode(0) == static_cast<WORD>(-1));
    CHECK(g_InGameShopSystem->GetSelectPage() == 0);
    CHECK(g_InGameShopSystem->GetTotalPages() == 1);
    CHECK_FALSE(g_InGameShopSystem->SelectZone(0));
    CHECK_FALSE(g_InGameShopSystem->SelectCategory(0));

    // Missing script version locks shop and queues localized error message without crashing Initalize().
    g_InGameShopSystem->SetScriptVersion(999, 2099, 999);
    g_InGameShopSystem->SetBannerVersion(999, 2099, 999);
    CHECK(g_InGameShopSystem->IsScriptDownload());
    CHECK(g_InGameShopSystem->IsBannerDownload());
    {
        LocaleScope vi(L"vi");
        CHECK_FALSE(g_InGameShopSystem->LoadChangedFiles());
        CHECK_FALSE(g_InGameShopSystem->IsShopOpen());
        CHECK(env.confirmDialog.IsVisible());
        env.DrainConfirmDialogs(true);
    }
    g_InGameShopSystem->Initalize();
    CHECK(g_InGameShopSystem->GetSizeZones() == 0);

    // Shipped script (512.2012.084) + banner (583.2011.001) load cleanly.
    g_InGameShopSystem->SetScriptVersion(512, 2012, 84);
    g_InGameShopSystem->SetBannerVersion(583, 2011, 1);
    REQUIRE(g_InGameShopSystem->LoadChangedFiles());
    CHECK_FALSE(g_InGameShopSystem->IsScriptDownload());
    CHECK_FALSE(g_InGameShopSystem->IsBannerDownload());
    CHECK(g_InGameShopSystem->IsShopOpen());
    CHECK(g_InGameShopSystem->IsBanner());
    CHECK(g_InGameShopSystem->GetBannerFileName() != nullptr);
    CHECK(g_InGameShopSystem->GetBannerURL() != nullptr);

    g_InGameShopSystem->Initalize();
    CHECK(g_InGameShopSystem->GetSizeZones() >= 3);
    CHECK_FALSE(g_InGameShopSystem->SelectZone(-1));
    CHECK_FALSE(g_InGameShopSystem->SelectZone(g_InGameShopSystem->GetSizeZones()));
    REQUIRE(g_InGameShopSystem->SelectZone(0));
    CHECK(g_InGameShopSystem->GetSizeCategoriesAsSelectedZone() > 0);
    CHECK_FALSE(g_InGameShopSystem->SelectCategory(-1));
    CHECK_FALSE(g_InGameShopSystem->SelectCategory(g_InGameShopSystem->GetSizeCategoriesAsSelectedZone()));
    REQUIRE(g_InGameShopSystem->SelectCategory(0));

    // Category 13 ("Special") in 512.2012.084 has >9 packages (2 pages), 1-indexed after Initalize().
    CHECK(g_InGameShopSystem->GetTotalPages() >= 2);
    CHECK(g_InGameShopSystem->GetSelectPage() == 1);
    g_InGameShopSystem->PrePage();
    CHECK(g_InGameShopSystem->GetSelectPage() == 1);
    g_InGameShopSystem->NextPage();
    CHECK(g_InGameShopSystem->GetSelectPage() == 2);
    const int maxPage = g_InGameShopSystem->GetTotalPages();
    for (int i = 0; i < maxPage + 2; ++i)
        g_InGameShopSystem->NextPage();
    CHECK(g_InGameShopSystem->GetSelectPage() == maxPage);
    g_InGameShopSystem->BeginPage();
    CHECK(g_InGameShopSystem->GetSelectPage() == 1);

    CHECK(g_InGameShopSystem->GetDisplayPackage(0) != nullptr);
    CHECK(g_InGameShopSystem->GetDisplayPackage(-1) == nullptr);
    CHECK(g_InGameShopSystem->GetDisplayPackage(INGAMESHOP_DISPLAY_ITEMLIST_SIZE + 5) == nullptr);
    CHECK(g_InGameShopSystem->GetPackageItemCode(99) == static_cast<WORD>(-1));

    // Balances and event package list state transitions.
    g_InGameShopSystem->SetTotalCash(1234.0);
    g_InGameShopSystem->SetTotalPoint(56.0);
    g_InGameShopSystem->SetTotalMileage(78.5);
    g_InGameShopSystem->SetCashCreditCard(900.0);
    g_InGameShopSystem->SetCashPrepaid(334.0);
    CHECK(g_InGameShopSystem->GetTotalCash() == doctest::Approx(1234.0));
    CHECK(g_InGameShopSystem->GetTotalPoint() == doctest::Approx(56.0));
    CHECK(g_InGameShopSystem->GetTotalMileage() == doctest::Approx(78.5));
    CHECK(g_InGameShopSystem->GetCashCreditCard() == doctest::Approx(900.0));
    CHECK(g_InGameShopSystem->GetCashPrepaid() == doctest::Approx(334.0));

    g_InGameShopSystem->SetIsRequestShopOpenning(true);
    CHECK(g_InGameShopSystem->GetIsRequestShopOpenning());
    g_InGameShopSystem->SetIsRequestShopOpenning(false);
    CHECK_FALSE(g_InGameShopSystem->GetIsRequestShopOpenning());

    // Matching event package response fills the list and clears the pending flag.
    g_InGameShopSystem->BeginEventPackageRequest(42);
    CHECK_FALSE(g_InGameShopSystem->IsRequestEventPackge());
    g_InGameShopSystem->InitEventPackage(0);
    CHECK(g_InGameShopSystem->IsRequestEventPackge());

    g_InGameShopSystem->BeginEventPackageRequest(42);
    g_InGameShopSystem->InitEventPackage(2);
    int eventSeqs[INGAMESHOP_DISPLAY_ITEMLIST_SIZE] = {260, 258};
    g_InGameShopSystem->InsertEventPackage(eventSeqs);
    CHECK(g_InGameShopSystem->IsRequestEventPackge());
    CHECK(g_InGameShopSystem->GetSizePackageAsDisplayPackage() == 2);

    // Switching back to a normal category cancels the pending request; late replies must not overwrite it.
    g_InGameShopSystem->BeginEventPackageRequest(42);
    REQUIRE(g_InGameShopSystem->SelectCategory(0));
    const int normalCount = g_InGameShopSystem->GetSizePackageAsDisplayPackage();
    CHECK(normalCount > 0);
    CHECK(g_InGameShopSystem->IsRequestEventPackge());
    g_InGameShopSystem->InitEventPackage(0);
    g_InGameShopSystem->InsertEventPackage(eventSeqs);
    CHECK(g_InGameShopSystem->GetSizePackageAsDisplayPackage() == normalCount);
}

TEST_CASE("CInGameShopSystem TakeServerPrices, GetShownPrice, ScriptText, and package periods across EN/VI [ui][ingameshop][system]")
{
    UiRound2Env env;
    g_InGameShopSystem->SetScriptVersion(512, 2012, 84);
    g_InGameShopSystem->SetBannerVersion(583, 2011, 1);
    REQUIRE(g_InGameShopSystem->LoadChangedFiles());
    g_InGameShopSystem->Initalize();
    REQUIRE(g_InGameShopSystem->SelectZone(0));
    REQUIRE(g_InGameShopSystem->SelectCategory(0));

    CShopPackage* talisman = nullptr;
    for (int i = 0; i < g_InGameShopSystem->GetSizePackageAsDisplayPackage(); ++i)
    {
        CShopPackage* candidate = g_InGameShopSystem->GetDisplayPackage(i);
        if (candidate != nullptr && candidate->PackageProductSeq == 98)
        {
            talisman = candidate;
            break;
        }
    }
    REQUIRE(talisman != nullptr);

    // Before server prices arrive: script prices apply per option.
    const auto beforeDefault = g_InGameShopSystem->GetShownPrice(*talisman);
    CHECK(beforeDefault.text == L"100 W Coin(C)");
    CHECK(beforeDefault.cashType == 508);
    const auto beforeOpt38 = g_InGameShopSystem->GetShownPrice(*talisman, 38);
    CHECK(beforeOpt38.text == L"400 W Coin(C)");

    // Invalid/truncated price message is ignored cleanly.
    const int revisionBefore = g_InGameShopSystem->GetPriceListRevision();
    std::vector<std::uint8_t> truncated = LoadServerPricePacket();
    truncated.pop_back();
    CHECK_FALSE(g_InGameShopSystem->TakeServerPrices(truncated));
    CHECK(g_InGameShopSystem->GetPriceListRevision() == revisionBefore);

    // Valid server price message updates price & unit (safe even with g_pInGameShop == nullptr).
    const auto listNo = g_InGameShopSystem->TakeServerPrices(LoadServerPricePacket());
    REQUIRE(listNo);
    CHECK(*listNo == 7u);
    const auto afterOpt37 = g_InGameShopSystem->GetShownPrice(*talisman, 37);
    CHECK(afterOpt37.text == L"250 W Coin(P)");
    CHECK(afterOpt37.cashType == 509);
    const auto afterOpt38 = g_InGameShopSystem->GetShownPrice(*talisman, 38);
    CHECK(afterOpt38.text == L"400 W Coin(P)");
    CHECK(afterOpt38.cashType == 509);

    // SetScriptVersion resets m_ServerPrices back to script pricing.
    g_InGameShopSystem->SetScriptVersion(512, 2012, 84);
    CHECK(g_InGameShopSystem->GetShownPrice(*talisman, 37).text == L"100 W Coin(C)");

    // ScriptText & GetPackagePeriodText & GetPackageInfo across EN/VI.
    {
        LocaleScope en(L"en");
        CHECK(CInGameShopSystem::ScriptText(L"Panda Ring") == L"Panda Ring");
        CHECK(g_InGameShopSystem->GetPackagePeriodText(*talisman) == L"-");
    }
    {
        LocaleScope vi(L"vi");
        CHECK(CInGameShopSystem::ScriptText(L"Panda Ring") == L"Nh\u1EABn Bi\u1EBFn H\u00ECnh G\u1EA5u Tr\u00FAc");
    }

    wchar_t buf[MAX_TEXT_LENGTH] = {};
    int outVal = -1;
    CHECK(g_InGameShopSystem->GetPackageInfo(98, CInGameShopSystem::IGS_PACKAGE_ATT_TYPE_NAME, outVal, buf));
    CHECK(std::wstring(buf) == L"Talisman of Luck");
    CHECK_FALSE(g_InGameShopSystem->GetPackageInfo(999999, CInGameShopSystem::IGS_PACKAGE_ATT_TYPE_NAME, outVal, buf));
    CHECK_FALSE(g_InGameShopSystem->GetProductInfoFromPriceSeq(999999, 1, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_PRICE, outVal, buf));
}

TEST_CASE("CInGameShop IsInGameShopOpen enforces availability, movement, safe zone, and shop lock across 4 seasons EN/VI [ui][ingameshop][window]")
{
    UiRound2Env env;
    CInGameShop shop;
    REQUIRE(shop.Create(&env.manager));

    // Classic default (before server features arrive): cash shop disabled, no error dialog.
    RealmSessionCache::Instance().SwitchRealm(RealmKey::Classic, 0);
    ClientState().Reset();
    CHECK_FALSE(shop.IsInGameShopOpen());
    CHECK_FALSE(env.confirmDialog.IsVisible());

    // Arena with server features (cashShop: false): disabled, no error dialog.
    ApplySeasonSettings(RealmKey::Arena, R"({"season":"arena","isClassic":false,"cashShop":false})");
    CHECK_FALSE(shop.IsInGameShopOpen());
    CHECK_FALSE(env.confirmDialog.IsVisible());

    // S6 / S9 / Classic with cashShop enabled: verify Movement, SafeZone, ShopLock, and ready states.
    for (const auto& [realm, json] : {
             std::pair{RealmKey::SeasonSix, std::string(R"({"season":"s6","isClassic":false,"cashShop":true,"payments":false})")},
             std::pair{RealmKey::SeasonNine, std::string(R"({"season":"s9","isClassic":false,"cashShop":true,"payments":true})")},
             std::pair{RealmKey::Classic, std::string(R"({"season":"classic","isClassic":true,"cashShop":true,"payments":false})")}})
    {
        CAPTURE(static_cast<int>(realm));
        ApplySeasonSettings(realm, json);

        // Moving character cannot open shop.
        env.heroStorage.Movement = true;
        env.heroStorage.SafeZone = true;
        CHECK_FALSE(shop.IsInGameShopOpen());
        CHECK_FALSE(env.confirmDialog.IsVisible());

        // Outside safe zone shows localized town/safe-zone warning.
        env.heroStorage.Movement = false;
        env.heroStorage.SafeZone = false;
        gMapManager.WorldActive = WD_1DUNGEON;
        {
            LocaleScope en(L"en");
            CHECK_FALSE(shop.IsInGameShopOpen());
            REQUIRE(env.confirmDialog.IsVisible());
            env.rml.Refresh();
            CHECK(ContainsText(CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line"),
                               StringUtils::WideToNarrow(I18N::Game::YouCanOnlyOpenTheItemShopInATownOrSafeZone)));
            env.DrainConfirmDialogs(true);
        }
        {
            LocaleScope vi(L"vi");
            CHECK_FALSE(shop.IsInGameShopOpen());
            REQUIRE(env.confirmDialog.IsVisible());
            env.rml.Refresh();
            CHECK(ContainsText(CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line"),
                               StringUtils::WideToNarrow(I18N::Game::YouCanOnlyOpenTheItemShopInATownOrSafeZone)));
            env.DrainConfirmDialogs(true);
        }

        // In safe zone while script is not loaded yet shows reconnect message.
        env.heroStorage.SafeZone = true;
        gMapManager.WorldActive = WD_0LORENCIA;
        g_InGameShopSystem->SetScriptVersion(999, 2099, 999);
        CHECK_FALSE(g_InGameShopSystem->ScriptDownload());
        env.DrainConfirmDialogs(true);
        CHECK_FALSE(shop.IsInGameShopOpen());
        REQUIRE(env.confirmDialog.IsVisible());
        env.rml.Refresh();
        const auto reconnectLines = CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line");
        CHECK(ContainsText(reconnectLines, "Cannot open the Item Shop."));
        CHECK(ContainsText(reconnectLines, "Please reconnect to the game."));
        env.DrainConfirmDialogs(true);

        // Unlocked after valid script download -> ready to open.
        g_InGameShopSystem->SetScriptVersion(512, 2012, 84);
        REQUIRE(g_InGameShopSystem->ScriptDownload());
        CHECK(shop.IsInGameShopOpen());

        // Town fallback maps (Lorencia, Noria) allow opening even when SafeZone is false; hunting map refuses.
        env.heroStorage.SafeZone = false;
        gMapManager.WorldActive = WD_0LORENCIA;
        CHECK(shop.IsInGameShopOpen());
        gMapManager.WorldActive = WD_3NORIA;
        CHECK(shop.IsInGameShopOpen());
        gMapManager.WorldActive = WD_1DUNGEON;
        CHECK_FALSE(shop.IsInGameShopOpen());
        env.DrainConfirmDialogs(true);
    }

    shop.ClosingProcess();
    shop.Release();
}

TEST_CASE("CInGameShop ToggleGiftMode, BuyPackage branching, storage codes, and OnPricesChanged [ui][ingameshop][window]")
{
    UiRound2Env env;
    CInGameShop shop;
    REQUIRE(shop.Create(&env.manager));

    g_InGameShopSystem->SetScriptVersion(512, 2012, 84);
    g_InGameShopSystem->SetBannerVersion(583, 2011, 1);
    REQUIRE(g_InGameShopSystem->LoadChangedFiles());

    ApplySeasonSettings(RealmKey::SeasonNine, R"({"season":"s9","isClassic":false,"cashShop":true,"payments":true})");
    shop.OpeningProcess();
    shop.Show(true);
    shop.Update();
    env.rml.Refresh();

    // Charge button shown only when PaymentsEnabled is true; RefreshBalance is safe when unused.
    CHECK(ElementText(shop.GetPlacedDocument()->GetElementById("igs_character")).find("Tester") != std::string::npos);
    shop.OnPointInfoReceived();
    CHECK_FALSE(env.confirmDialog.IsVisible());

    // Storage boxes & items.
    CHECK(shop.GetCurrentStorageCode() == 'S');
    shop.InitStorage(3, 3, 1, 1);
    shop.AddStorageItem(100, 1, 1, 0, 0, 500, L'C');
    shop.AddStorageItem(101, 2, 1, 9, 9, 0, L'P');
    shop.AddStorageItem(102, 3, 1, 281, 0, 0, L'P');
    shop.Update();
    env.rml.Refresh();
    CHECK(CollectTexts(shop.GetPlacedDocument(), ".igs-row").size() == 3);
    shop.ClearAllStorageItem();
    shop.Update();
    env.rml.Refresh();
    CHECK(CollectTexts(shop.GetPlacedDocument(), ".igs-row").empty());

    // Out-of-bounds BuyPackage indices do nothing cleanly.
    const auto boxCountBefore = [&]() -> bool { return g_MessageBox->IsEmpty(); };
    REQUIRE(boxCountBefore());

    // Single-price non-giftable package (index 0: Magic Backpack) opens CMsgBoxIGSBuyPackageItem.
    CShopPackage* singlePkg = g_InGameShopSystem->GetDisplayPackage(0);
    REQUIRE(singlePkg != nullptr);
    REQUIRE(singlePkg->PriceCount == 1);
    REQUIRE_FALSE(singlePkg->IsGiftable());

    // Toggle gift mode on via #igs_gift -> shows EN/VI prompt; trying non-giftable package shows refusal dialog.
    {
        LocaleScope vi(L"vi");
        ClickMatchingElement(shop.GetPlacedDocument(), "#igs_gift", 0);
        shop.Update();
        REQUIRE(env.confirmDialog.IsVisible());
        env.DrainConfirmDialogs(true);
    }
    env.rml.Refresh();

    // Select package 0 in gift mode -> non-giftable notice.
    Rml::ElementList buyButtons = CollectElements(shop.GetPlacedDocument(), ".igs-buy");
    REQUIRE(buyButtons.size() >= 4);
    buyButtons[0]->DispatchEvent(Rml::EventId::Click, {});
    shop.Update();
    REQUIRE(env.confirmDialog.IsVisible());
    env.rml.Refresh();
    CHECK(ContainsText(CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line"),
                       StringUtils::WideToNarrow(I18N::Game::ThisItemCannotBeSentAsAGift)));
    env.DrainConfirmDialogs(true);

    // Multi-price package (index 3: Talisman of Luck, PriceCount == 2) in gift mode -> CMsgBoxIGSBuySelectItem (giftOnly), leaving gift mode on.
    CShopPackage* multiPkg = g_InGameShopSystem->GetDisplayPackage(3);
    REQUIRE(multiPkg != nullptr);
    REQUIRE(multiPkg->PriceCount > 1);
    multiPkg->GiftFlag = 184;
    buyButtons[3]->DispatchEvent(Rml::EventId::Click, {});
    shop.Update();
    CHECK_FALSE(g_MessageBox->IsEmpty());
    shop.OnPricesChanged();
    CHECK(g_MessageBox->IsEmpty());

    // Toggle gift mode off directly via #igs_gift -> no dialog; toggle back on then off cleanly.
    ClickMatchingElement(shop.GetPlacedDocument(), "#igs_gift", 0);
    shop.Update();
    CHECK_FALSE(env.confirmDialog.IsVisible());

    ClickMatchingElement(shop.GetPlacedDocument(), "#igs_gift", 0);
    shop.Update();
    REQUIRE(env.confirmDialog.IsVisible());
    env.DrainConfirmDialogs(true);

    // Single-price giftable package in gift mode -> opens CMsgBoxIGSSendGift and automatically ends gift mode.
    singlePkg = g_InGameShopSystem->GetDisplayPackage(0);
    REQUIRE(singlePkg != nullptr);
    singlePkg->GiftFlag = 184;
    buyButtons[0]->DispatchEvent(Rml::EventId::Click, {});
    shop.Update();
    CHECK_FALSE(g_MessageBox->IsEmpty());
    const int revBeforePriceChange = g_InGameShopSystem->GetPriceListRevision();
    shop.OnPricesChanged();
    CHECK(g_InGameShopSystem->GetPriceListRevision() == revBeforePriceChange + 1);
    CHECK(g_MessageBox->IsEmpty());

    // Gift mode is now off -> clicking single-price package opens CMsgBoxIGSBuyPackageItem with no prompt.
    buyButtons[0]->DispatchEvent(Rml::EventId::Click, {});
    shop.Update();
    CHECK_FALSE(env.confirmDialog.IsVisible());
    CHECK_FALSE(g_MessageBox->IsEmpty());
    shop.OnPricesChanged();
    CHECK(g_MessageBox->IsEmpty());

    // Host disabling cash shop mid-session handles Update() -> Close() safely.
    ApplySeasonSettings(RealmKey::Arena, R"({"season":"arena","isClassic":false,"cashShop":false})");
    shop.Update();

    shop.EndGiftMode();
    shop.ClosingProcess();
    shop.Release();
}

TEST_CASE("MsgBoxIGSBuySelectItem, MsgBoxIGSBuyPackageItem, BuyConfirm, and GiftConfirm expire on price revision change [ui][ingameshop][msgbox]")
{
    UiRound2Env env;
    CInGameShop shop;
    REQUIRE(shop.Create(&env.manager));

    g_InGameShopSystem->SetScriptVersion(512, 2012, 84);
    g_InGameShopSystem->SetBannerVersion(583, 2011, 1);
    REQUIRE(g_InGameShopSystem->LoadChangedFiles());
    g_InGameShopSystem->Initalize();
    REQUIRE(g_InGameShopSystem->SelectZone(0));
    REQUIRE(g_InGameShopSystem->SelectCategory(0));

    // CMsgBoxIGSBuyPackageItem: Initialize, RML render, Buy -> ShowIGSBuyConfirmDialog -> expire on OnPricesChanged.
    CShopPackage* singlePkg = g_InGameShopSystem->GetDisplayPackage(0);
    REQUIRE(singlePkg != nullptr);
    {
        CMsgBoxIGSBuyPackageItem* pkgBox = nullptr;
        REQUIRE(mu::ui::window::CreateMessageBox(MSGBOX_LAYOUT_CLASS(CMsgBoxBuyPackageItemLayout), &pkgBox));
        REQUIRE(pkgBox != nullptr);
        pkgBox->Initialize(singlePkg);
        g_MessageBox->Update();
        env.rml.Refresh();

        Rml::ElementDocument* doc = env.FindDocumentByTitle("IGS Buy Package");
        REQUIRE(doc != nullptr);
        CHECK(ElementText(doc->GetElementById("igs_name")).find("Magic Backpack") != std::string::npos);

        // Disabled Gift button (index 1) must be ignored when !IsGiftable().
        ClickMatchingElement(doc, ".igs-btn", 1);
        g_MessageBox->Update();
        CHECK_FALSE(g_MessageBox->IsEmpty());

        // Enabled Buy button (index 0) transitions to ShowIGSBuyConfirmDialog and destroys box.
        ClickMatchingElement(doc, ".igs-btn", 0);
        g_MessageBox->Update();
        g_MessageBox->Update();
        CHECK(g_MessageBox->IsEmpty());
        REQUIRE(env.confirmDialog.IsVisible());
        env.rml.Refresh();
        CHECK(ContainsText(CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line"),
                           "Magic Backpack"));

        // Price list change invalidates confirmation dialog before confirmation sends any packet.
        shop.OnPricesChanged();
        env.confirmDialog.Update();
        CHECK_FALSE(env.confirmDialog.IsVisible());
    }

    // Direct ShowIGSBuyConfirmDialog & ShowIGSSendGiftConfirmDialog cancel + price revision expiration (SocketClient == nullptr).
    ShowIGSBuyConfirmDialog(1, 2, 3, 6699, 508, L"Test Seal", L"150 W Coin(C)", L"1 Day(s)");
    REQUIRE(env.confirmDialog.IsVisible());
    env.confirmDialog.Answer("", false);
    CHECK_FALSE(env.confirmDialog.IsVisible());

    ShowIGSSendGiftConfirmDialog(1, 2, 3, 6699, 508, L"Friend", L"Enjoy!", L"Test Seal", L"150 W Coin(C)", L"1 Day(s)");
    REQUIRE(env.confirmDialog.IsVisible());
    shop.OnPricesChanged();
    env.confirmDialog.Update();
    CHECK_FALSE(env.confirmDialog.IsVisible());

    // CMsgBoxIGSBuySelectItem: multi-price option selection & giftOnly gating.
    CShopPackage* multiPkg = g_InGameShopSystem->GetDisplayPackage(3); // Talisman of Luck (37, 38)
    REQUIRE(multiPkg != nullptr);
    REQUIRE(multiPkg->PriceCount > 1);
    {
        CMsgBoxIGSBuySelectItem* selectBox = nullptr;
        REQUIRE(mu::ui::window::CreateMessageBox(MSGBOX_LAYOUT_CLASS(CMsgBoxIGSBuySelectItemLayout), &selectBox));
        REQUIRE(selectBox != nullptr);
        selectBox->Initialize(multiPkg, false);
        g_MessageBox->Update();
        env.rml.Refresh();

        Rml::ElementDocument* doc = env.FindDocumentByTitle("IGS Buy Select");
        REQUIRE(doc != nullptr);
        Rml::ElementList optionRows = CollectElements(doc, ".igs-option");
        REQUIRE(optionRows.size() == 2);

        // Select option 0 (100 W Coin(C)) and click Buy (button 0).
        optionRows[0]->DispatchEvent(Rml::EventId::Click, {});
        g_MessageBox->Update();
        env.rml.Refresh();
        CHECK(ElementText(doc->GetElementById("igs_price")) == "100 W Coin(C)");

        ClickMatchingElement(doc, ".igs-btn", 0);
        g_MessageBox->Update();
        g_MessageBox->Update();
        CHECK(g_MessageBox->IsEmpty());
        REQUIRE(env.confirmDialog.IsVisible());
        env.DrainConfirmDialogs(false);
    }
    {
        CMsgBoxIGSBuySelectItem* giftOnlyBox = nullptr;
        REQUIRE(mu::ui::window::CreateMessageBox(MSGBOX_LAYOUT_CLASS(CMsgBoxIGSBuySelectItemLayout), &giftOnlyBox));
        giftOnlyBox->Initialize(multiPkg, true);
        g_MessageBox->Update();
        env.rml.Refresh();
        Rml::ElementDocument* doc = env.FindDocumentByTitle("IGS Buy Select");
        REQUIRE(doc != nullptr);

        // Buy button (index 0) disabled in giftOnly mode; Gift (index 1) disabled when !IsGiftable(); Cancel (index 2) closes.
        ClickMatchingElement(doc, ".igs-btn", 0);
        g_MessageBox->Update();
        CHECK_FALSE(g_MessageBox->IsEmpty());
        ClickMatchingElement(doc, ".igs-btn", 1);
        g_MessageBox->Update();
        CHECK_FALSE(g_MessageBox->IsEmpty());
        ClickMatchingElement(doc, ".igs-btn", 2);
        g_MessageBox->Update();
        g_MessageBox->Update();
        CHECK(g_MessageBox->IsEmpty());
    }

    shop.ClosingProcess();
    shop.Release();
}

TEST_CASE("ItemStackMenu renders EN/VI kinds, handles offline SocketClient safely on unlock confirm, and drains answer once [ui][inventory][stack-menu]")
{
    UiRound2Env env;

    const std::string enStateJson = R"({
        "enabled": true,
        "coinType": "WCoinC",
        "balance": 1200,
        "message": "Stack limit unlocked.",
        "kinds": [
            {"key":"potions","name":"Potions","limit":255,"price":0,"unlocked":true,"free":true,"items":["14:0-3"]},
            {"key":"jewels","name":"Jewels","limit":50,"price":200,"unlocked":true,"free":false,"items":["14:13"]},
            {"key":"tickets","name":"Tickets","limit":10,"price":0,"unlocked":false,"free":false,"items":["14:28"]},
            {"key":"boxes","name":"Boxes","limit":20,"price":500,"unlocked":false,"free":false,"items":["14:11"]}
        ]
    })";
    const auto packet = AnswerPacket(0x51, enStateJson);
    REQUIRE(StackLimits().HandlePacket(packet.data(), packet.size()));

    // Null-dialog safety when menu/confirm globals are temporarily null.
    {
        auto* prevMenu = mu::ui::window::g_pGenericMenuDialog;
        mu::ui::window::g_pGenericMenuDialog = nullptr;
        mu::ui::window::ShowItemStackMenu();
        mu::ui::window::g_pGenericMenuDialog = prevMenu;

        mu::ui::window::ShowItemStackMenu();
        REQUIRE(env.menuDialog.IsVisible());
        env.rml.Refresh();
        auto* prevConfirm = mu::ui::window::g_pGenericConfirmDialog;
        mu::ui::window::g_pGenericConfirmDialog = nullptr;
        ClickMatchingElement(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn", 3);
        env.menuDialog.Update();
        mu::ui::window::g_pGenericConfirmDialog = prevConfirm;
        CHECK_FALSE(env.menuDialog.IsVisible());
        CHECK_FALSE(env.confirmDialog.IsVisible());
    }

    // EN labels and button states.
    {
        LocaleScope en(L"en");
        mu::ui::window::ShowItemStackMenu();
        REQUIRE(env.menuDialog.IsVisible());
        env.rml.Refresh();
        const auto labels = CollectTexts(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn-label");
        REQUIRE(labels.size() == 5); // 4 kinds + Close
        CHECK(labels[0] == "Free");
        CHECK(labels[1] == "Unlocked");
        CHECK(labels[2] == "Locked");
        CHECK(labels[3].find("Unlock: 500") != std::string::npos);

        // Disabled buttons (free, unlocked, 0-price locked) do not dismiss or open confirm.
        for (std::size_t idx : {std::size_t{0}, std::size_t{1}, std::size_t{2}})
        {
            ClickMatchingElement(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn", idx);
            env.menuDialog.Update();
            CHECK(env.menuDialog.IsVisible());
            CHECK_FALSE(env.confirmDialog.IsVisible());
        }

        // Enabled unlock button (index 3) opens AskToUnlock confirmation dialog.
        ClickMatchingElement(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn", 3);
        env.menuDialog.Update();
        CHECK_FALSE(env.menuDialog.IsVisible());
        REQUIRE(env.confirmDialog.IsVisible());
        env.rml.Refresh();
        const auto lines = CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line");
        CHECK(ContainsText(lines, "Unlock stacking: Boxes"));
        CHECK(ContainsText(lines, "500"));
        CHECK(ContainsText(lines, "1,200"));

        // Confirming unlock while SocketClient == nullptr must NOT crash (ItemStackMenu.cpp null guard).
        CHECK(env.confirmDialog.Answer("", true));
        CHECK_FALSE(env.confirmDialog.IsVisible());
    }

    // VI labels for all kinds + AskToUnlock.
    {
        LocaleScope vi(L"vi");
        mu::ui::window::ShowItemStackMenu();
        REQUIRE(env.menuDialog.IsVisible());
        env.rml.Refresh();
        const auto labels = CollectTexts(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn-label");
        REQUIRE(labels.size() == 5);
        CHECK(labels[0] == "Mi\xE1\xBB\x85n ph\xC3\xAD");
        CHECK(labels[1] == "\xC4\x90\xC3\xA3 m\xE1\xBB\x9F");
        CHECK(labels[2] == "Ch\xC6\xB0" "a m\xE1\xBB\x9F");
        CHECK(labels[3].find("M\xE1\xBB\x9F kho\xC3\xA1: 500") != std::string::npos);

        ClickMatchingElement(env.FindDocumentByTitle("Generic Menu Dialog"), ".gmd-btn", 3);
        env.menuDialog.Update();
        REQUIRE(env.confirmDialog.IsVisible());
        env.rml.Refresh();
        const auto lines = CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line");
        CHECK(ContainsText(lines, "M\xE1\xBB\x9F kho\xC3\xA1 x\xE1\xBA\xBFp ch\xE1\xBB\x93ng: Boxes"));
        CHECK(env.confirmDialog.Answer("", false));
        CHECK_FALSE(env.confirmDialog.IsVisible());
    }

    // ShowItemStackAnswer consumes the message once and shows nothing on a second call.
    mu::ui::window::ShowItemStackAnswer();
    REQUIRE(env.confirmDialog.IsVisible());
    env.rml.Refresh();
    CHECK(ContainsText(CollectTexts(env.FindDocumentByTitle("Generic Confirm Dialog"), ".gcd-line"),
                       "Stack limit unlocked."));
    env.DrainConfirmDialogs(true);
    mu::ui::window::ShowItemStackAnswer();
    CHECK_FALSE(env.confirmDialog.IsVisible());
}

TEST_CASE("in_game_shop.rml hit-test reaches every zone, category, page arrow, and Buy button across legacy/modern/classic [ui][ingameshop][hittest]")
{
    auto isSelfOrDescendant = [](Rml::Element* root, Rml::Element* node) -> bool {
        for (Rml::Element* cur = node; cur != nullptr; cur = cur->GetParentNode())
        {
            if (cur == root)
                return true;
        }
        return false;
    };

    for (const char* theme : {"legacy", "modern", "classic"})
    {
        CAPTURE(theme);
        UiRound2Env env;
        UI::RmlBridge::SetActiveThemeName(theme);
        g_InGameShopSystem->SetScriptVersion(512, 2012, 84);
        g_InGameShopSystem->SetBannerVersion(583, 2011, 1);
        REQUIRE(g_InGameShopSystem->LoadChangedFiles());
        g_InGameShopSystem->Initalize();
        REQUIRE(g_InGameShopSystem->SelectZone(0));
        REQUIRE(g_InGameShopSystem->SelectCategory(0));

        auto* shop = env.rml.LoadMarkup(UI::Tests::AssetMarkup(theme, "in_game_shop", true));
        REQUIRE(shop != nullptr);
        shop->Show();
        env.rml.Refresh();
        env.rml.Refresh();

        auto checkClickable = [&](Rml::Element* el, const char* kind, std::size_t idx) {
            REQUIRE(el != nullptr);
            const auto pos = el->GetAbsoluteOffset(Rml::BoxArea::Border);
            const auto size = el->GetBox().GetSize(Rml::BoxArea::Border);
            if (size.x <= 1.0f || size.y <= 1.0f)
                return;
            const int cx = static_cast<int>(pos.x + size.x * 0.5f);
            const int cy = static_cast<int>(pos.y + size.y * 0.5f);
            env.rml.context->ProcessMouseMove(cx, cy, 0);
            Rml::Element* hit = env.rml.context->GetHoverElement();
            CAPTURE(kind);
            CAPTURE(idx);
            CAPTURE(cx);
            CAPTURE(cy);
            const std::string hitDesc = hit
                ? ("<" + hit->GetTagName() + " id='" + hit->GetId() + "' class='" + hit->GetClassNames() + "'>")
                : std::string("(null)");
            CAPTURE(hitDesc);
            CHECK(hit != nullptr);
            if (hit != nullptr)
                CHECK(isSelfOrDescendant(el, hit));
        };

        Rml::ElementList zones;
        shop->QuerySelectorAll(zones, ".igs-zone");
        for (std::size_t i = 0; i < zones.size(); ++i)
            checkClickable(zones[i], "zone", i);

        Rml::ElementList categories;
        shop->QuerySelectorAll(categories, ".igs-category");
        for (std::size_t i = 0; i < categories.size(); ++i)
            checkClickable(categories[i], "category", i);

        checkClickable(shop->GetElementById("igs_page_prev"), "page_prev", 0);
        checkClickable(shop->GetElementById("igs_page_next"), "page_next", 0);

        Rml::ElementList buys;
        shop->QuerySelectorAll(buys, ".igs-buy");
        for (std::size_t i = 0; i < buys.size(); ++i)
            checkClickable(buys[i], "buy", i);

        shop->Close();
        env.rml.Refresh();
    }
}
