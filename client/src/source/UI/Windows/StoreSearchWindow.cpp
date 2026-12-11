#include "stdafx.h"
#include "UI/Windows/StoreSearchWindow.h"

#include "Audio/DSPlaySound.h"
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

#include <RmlUi/Core/ElementDocument.h>

#include <algorithm>
#include <cctype>

namespace
{
Rml::String LowerString(const Rml::String& text)
{
    Rml::String out = text;
    std::transform(out.begin(), out.end(), out.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
    return out;
}
} // namespace

namespace mu::ui::window
{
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
    m_PendingOpenKey = -1;
}

void CStoreSearchWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_PendingOpenKey = -1;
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

    if (m_PendingOpenKey >= 0)
    {
        const int key = m_PendingOpenKey;
        m_PendingOpenKey = -1;
        if (CHARACTER* seller = CPersonalShopTitleImp::GetObjPtr()->FindCharacter(key))
        {
            if (SocketClient != nullptr)
                SocketClient->ToGameServer()->SendPlayerShopItemListRequest(seller->Key, MU_C16(seller->ID));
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
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("inspect_label", &model.inspectLabel);
    c.Bind("empty_text", &model.emptyText);
    c.Bind("query", &model.query);

    auto row = c.RegisterStruct<StoreSearchUiRow>();
    row.RegisterMember("player_key", &StoreSearchUiRow::playerKey);
    row.RegisterMember("seller", &StoreSearchUiRow::seller);
    row.RegisterMember("title", &StoreSearchUiRow::title);
    c.RegisterArray<std::vector<StoreSearchUiRow>>();
    c.Bind("stores", &model.stores);

    c.BindEventCallback("store_search_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        SyncRmlModel();
    });
    c.BindEventCallback("store_search_open", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (!args.empty())
            m_PendingOpenKey = args[0].Get<int>();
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

    SyncField(binder, &StoreSearchRmlModel::title, "title", Rml::String("Personal Store Search"));
    SyncField(binder, &StoreSearchRmlModel::exitTooltip, "exit_tooltip",
              StringUtils::WideToNarrow(I18N::Game::Close388));
    SyncField(binder, &StoreSearchRmlModel::refreshLabel, "refresh_label", Rml::String("Refresh"));
    SyncField(binder, &StoreSearchRmlModel::inspectLabel, "inspect_label", Rml::String("Inspect"));
    SyncField(binder, &StoreSearchRmlModel::emptyText, "empty_text", Rml::String("No nearby personal stores."));

    std::vector<CPersonalShopTitleImp::OpenStoreInfo> openStores;
    CPersonalShopTitleImp::GetObjPtr()->GetOpenStores(openStores);
    const Rml::String filter = LowerString(m_RmlView.GetModel().query);

    std::vector<StoreSearchUiRow> rows;
    for (const auto& entry : openStores)
    {
        const Rml::String seller = StringUtils::WideToNarrow(entry.seller.c_str());
        const Rml::String title = StringUtils::WideToNarrow(entry.title.c_str());
        if (!filter.empty() && LowerString(seller).find(filter) == Rml::String::npos &&
            LowerString(title).find(filter) == Rml::String::npos)
            continue;
        rows.push_back({entry.key, seller, title});
    }
    SyncField(binder, &StoreSearchRmlModel::stores, "stores", std::move(rows));
}
} // namespace mu::ui::window
