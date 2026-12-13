#include "stdafx.h"
#include "UI/Windows/StoreSearchWindow.h"

#include "Audio/DSPlaySound.h"
#include "Core/Utilities/StringUtils.h"
#include "Core/Utilities/StringUtils.h"
#include "GameLogic/Items/PersonalShopTitleImp.h"
#include "I18N/All.h"
#include "Network/Server/WSclient.h"
#include "UI/Core/WindowManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlNativeTextSize.h"
#include "UI/RmlBridge/RmlPointer.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "UI/Windows/S9FeatureShared.h"

#include <RmlUi/Core/ElementDocument.h>

#include <algorithm>
#include <map>
#include <set>

namespace mu::ui::window
{
namespace Features = GameLogic::SeasonNine::Features;

CStoreSearchWindow::CStoreSearchWindow() = default;

CStoreSearchWindow::~CStoreSearchWindow()
{
    Release();
}

bool CStoreSearchWindow::Create(CManager* pNewUIMng)
{
    if (pNewUIMng == nullptr)
        return false;
    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(INTERFACE_STORE_SEARCH, this);
    BuildRmlUi();
    Show(false);
    return true;
}

void CStoreSearchWindow::Release()
{
    if (m_pNewUIMng != nullptr)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = nullptr;
    }
    m_RmlView.Release();
}

void CStoreSearchWindow::OpenningProcess()
{
    m_PendingClose = false;
    m_PendingSearch = false;
    m_PendingOpenKey = -1;
    m_PendingOpenSeller.clear();
}

void CStoreSearchWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_PendingSearch = false;
    m_PendingOpenKey = -1;
    m_PendingOpenSeller.clear();
    m_Result.reset();
    m_Status.clear();
    m_StatusError = false;
}

bool CStoreSearchWindow::UpdateMouseEvent()
{
    return !IsVisible() || !UI::RmlBridge::IsPointerOver(m_RmlView.Document());
}

bool CStoreSearchWindow::UpdateKeyEvent()
{
    if (IsVisible() && IsPress(VK_ESCAPE))
    {
        g_pNewUISystem->Hide(INTERFACE_STORE_SEARCH);
        PlayBuffer(SOUND_CLICK01);
        return false;
    }
    return true;
}

bool CStoreSearchWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    if (Features::ClassifyF5(data, size) != Features::F5Packet::StoreSearchResult)
        return false;

    const std::size_t declared = (static_cast<std::size_t>(data[1]) << 8) | data[2];
    Features::StoreSearchResult result;
    if (Features::ParseStoreSearchResult(Features::PayloadJson(data, std::min(size, declared)), result))
    {
        // An ok result's message is a notice (the "only a part was searched" one), not an error.
        m_Status = result.message;
        m_StatusError = !result.ok;
        if (!result.ok)
            result.results.clear();
        m_Result = std::move(result);
    }
    return true;
}

void CStoreSearchWindow::Search()
{
    const auto packet = Features::BuildStoreSearchPacket(m_RmlView.GetModel().query);
    if (!packet)
    {
        m_Status = s9::Text(I18N::Game::S9StoreSearchTooShort);
        m_StatusError = true;
        return;
    }
    m_Status.clear();
    s9::SendToGameServer(packet->data(), packet->size());
}

bool CStoreSearchWindow::Update()
{
    if (m_PendingClose)
    {
        m_PendingClose = false;
        if (IsVisible())
        {
            g_pNewUISystem->Hide(INTERFACE_STORE_SEARCH);
            PlayBuffer(SOUND_CLICK01);
        }
        return true;
    }

    if (m_PendingSearch)
    {
        m_PendingSearch = false;
        Search();
    }

    if (m_PendingOpenKey >= 0)
    {
        const int key = m_PendingOpenKey;
        std::string expectedSeller = std::move(m_PendingOpenSeller);
        m_PendingOpenKey = -1;
        m_PendingOpenSeller.clear();
        CHARACTER* seller = CPersonalShopTitleImp::GetObjPtr()->FindCharacter(key);
        const std::string actualSeller = seller != nullptr ? StringUtils::WideToNarrow(MU_WCHAR(seller->ID)) : std::string();
        if (seller != nullptr && !expectedSeller.empty() && actualSeller == expectedSeller)
        {
            if (SocketClient != nullptr)
                SocketClient->ToGameServer()->SendPlayerShopItemListRequest(seller->Key, MU_C16(seller->ID));
        }
        else
        {
            m_Status = "Seller is no longer nearby.";
            m_StatusError = true;
        }
    }

    SyncRmlModel();
    return true;
}

bool CStoreSearchWindow::Render()
{
    return true;
}

void CStoreSearchWindow::BuildRmlUi()
{
    m_RmlView.Ensure();
}

void CStoreSearchWindow::BindRmlModel(Rml::DataModelConstructor& c, StoreSearchRmlModel& model)
{
    c.Bind("text_px", &model.textPx);
    c.Bind("title", &model.title);
    c.Bind("exit_tooltip", &model.exitTooltip);
    c.Bind("search_label", &model.searchLabel);
    c.Bind("search_button", &model.searchButton);
    c.Bind("intro_text", &model.introText);
    c.Bind("status_text", &model.statusText);
    c.Bind("status_error", &model.statusError);
    c.Bind("empty_text", &model.emptyText);
    c.Bind("more_text", &model.moreText);
    c.Bind("inspect_label", &model.inspectLabel);
    c.Bind("walk_label", &model.walkLabel);
    c.Bind("query", &model.query);
    c.Bind("searched", &model.searched);

    auto row = c.RegisterStruct<StoreSearchUiRow>();
    row.RegisterMember("name", &StoreSearchUiRow::name);
    row.RegisterMember("where", &StoreSearchUiRow::where);
    row.RegisterMember("seller_id", &StoreSearchUiRow::sellerId);
    row.RegisterMember("nearby", &StoreSearchUiRow::nearby);
    row.RegisterMember("excellent", &StoreSearchUiRow::excellent);
    c.RegisterArray<std::vector<StoreSearchUiRow>>();
    c.Bind("results", &model.results);

    c.BindEventCallback("store_search_go", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingSearch = true;
    });
    c.BindEventCallback("store_search_open", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (!args.empty())
        {
            m_PendingOpenKey = args[0].Get<int>();
            m_PendingOpenSeller.clear();
            if (m_Result)
            {
                for (const auto& hit : m_Result->results)
                {
                    if (hit.sellerId == m_PendingOpenKey)
                    {
                        m_PendingOpenSeller = hit.seller;
                        break;
                    }
                }
            }
        }
    });
    c.BindEventCallback("store_search_exit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingClose = true;
    });
}

void CStoreSearchWindow::SyncRmlModel()
{
    BuildRmlUi();
    if (!m_RmlView.Document())
        return;

    UI::RmlBridge::SyncDocumentVisibilityInFront(m_RmlView.Document(), IsVisible());
    if (!IsVisible())
        return;

    UI::RmlBridge::SyncNativeTextSize(m_RmlView.Binder());
    auto& binder = m_RmlView.Binder();

    SyncField(binder, &StoreSearchRmlModel::title, "title", s9::Text(I18N::Game::S9StoreSearchTitle));
    SyncField(binder, &StoreSearchRmlModel::exitTooltip, "exit_tooltip", s9::Text(I18N::Game::Close388));
    SyncField(binder, &StoreSearchRmlModel::searchLabel, "search_label", s9::Text(I18N::Game::S9StoreSearchLabel));
    SyncField(binder, &StoreSearchRmlModel::searchButton, "search_button", s9::Text(I18N::Game::S9Search));
    SyncField(binder, &StoreSearchRmlModel::introText, "intro_text", s9::Text(I18N::Game::S9StoreSearchIntro));
    SyncField(binder, &StoreSearchRmlModel::statusText, "status_text", m_Status);
    SyncField(binder, &StoreSearchRmlModel::statusError, "status_error", m_StatusError);
    SyncField(binder, &StoreSearchRmlModel::emptyText, "empty_text", s9::Text(I18N::Game::S9StoreSearchNone));
    SyncField(binder, &StoreSearchRmlModel::inspectLabel, "inspect_label", s9::Text(I18N::Game::S9StoreSearchInspect));
    SyncField(binder, &StoreSearchRmlModel::walkLabel, "walk_label", s9::Text(I18N::Game::S9StoreSearchWalk));
    SyncField(binder, &StoreSearchRmlModel::searched, "searched", m_Result.has_value() && m_Result->ok);

    Rml::String more;
    std::vector<StoreSearchUiRow> rows;
    if (m_Result && m_Result->ok)
    {
        const int shown = static_cast<int>(m_Result->results.size());
        if (m_Result->total > shown)
            more = s9::Format(I18N::Game::S9StoreSearchShowing, shown, m_Result->total);

        std::vector<CPersonalShopTitleImp::OpenStoreInfo> openStores;
        CPersonalShopTitleImp::GetObjPtr()->GetOpenStores(openStores);
        std::map<int, std::string> nearby;
        for (const auto& store : openStores)
            nearby[store.key] = StringUtils::WideToNarrow(store.seller.c_str());

        for (const auto& hit : m_Result->results)
        {
            Rml::String name = hit.name + " - " + std::to_string(hit.price) + " " + hit.currency;
            Rml::String where = hit.seller;
            if (!hit.store.empty())
                where += " - " + hit.store;
            where += " - " + hit.mapName + " (" + std::to_string(hit.x) + ", " + std::to_string(hit.y) + ")";
            const auto it = nearby.find(hit.sellerId);
            const bool isNearby = it != nearby.end() && it->second == hit.seller;
            rows.push_back({std::move(name), std::move(where), hit.sellerId, isNearby, hit.excellent});
        }
    }
    SyncField(binder, &StoreSearchRmlModel::moreText, "more_text", more);
    SyncField(binder, &StoreSearchRmlModel::results, "results", std::move(rows));
}
} // namespace mu::ui::window
