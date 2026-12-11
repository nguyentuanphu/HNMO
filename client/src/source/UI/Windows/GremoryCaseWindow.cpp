#include "stdafx.h"
#include "UI/Windows/GremoryCaseWindow.h"

#include "Audio/DSPlaySound.h"
#include "Core/Utilities/StringUtils.h"
#include "I18N/All.h"
#include "UI/HUD/ChatLogWindow.h"
#include "UI/Core/WindowManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlNativeTextSize.h"
#include "UI/RmlBridge/RmlPointer.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <RmlUi/Core/ElementDocument.h>

#include <algorithm>

namespace mu::ui::window
{
CGremoryCaseWindow::CGremoryCaseWindow() = default;

CGremoryCaseWindow::~CGremoryCaseWindow()
{
    Release();
}

bool CGremoryCaseWindow::Create(CManager* pNewUIMng)
{
    if (pNewUIMng == nullptr)
        return false;
    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(INTERFACE_GREMORY_CASE, this);
    BuildRmlUi();
    Show(false);
    return true;
}

void CGremoryCaseWindow::Release()
{
    if (m_pNewUIMng != nullptr)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = nullptr;
    }
    m_RmlView.Release();
}

void CGremoryCaseWindow::OpenningProcess()
{
    m_PendingClose = false;
    m_PendingClaimId = 0;
}

void CGremoryCaseWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_PendingClaimId = 0;
}

bool CGremoryCaseWindow::UpdateMouseEvent()
{
    return !IsVisible() || !UI::RmlBridge::IsPointerOver(m_RmlView.Document());
}

bool CGremoryCaseWindow::UpdateKeyEvent()
{
    if (IsVisible() && IsPress(VK_ESCAPE))
    {
        g_pNewUISystem->Hide(INTERFACE_GREMORY_CASE);
        PlayBuffer(SOUND_CLICK01);
        return false;
    }
    return true;
}

bool CGremoryCaseWindow::Update()
{
    if (m_PendingClose)
    {
        m_PendingClose = false;
        if (IsVisible())
        {
            g_pNewUISystem->Hide(INTERFACE_GREMORY_CASE);
            PlayBuffer(SOUND_CLICK01);
        }
        return true;
    }

    if (m_PendingClaimId > 0)
    {
        const int claimId = m_PendingClaimId;
        m_PendingClaimId = 0;
        const auto it = std::find_if(m_Items.begin(), m_Items.end(),
                                     [claimId](const RewardItem& item) { return item.id == claimId; });
        if (it != m_Items.end())
        {
            const std::wstring msg = L"Claimed from Gremory Case: " + StringUtils::NarrowToWide(it->name.c_str());
            if (g_pChatListBox != nullptr)
                g_pChatListBox->AddText(L"", msg.c_str(), TYPE_SYSTEM_MESSAGE);
            m_Items.erase(it);
        }
    }

    SyncRmlModel();
    return true;
}

bool CGremoryCaseWindow::Render()
{
    return true;
}

void CGremoryCaseWindow::BuildRmlUi()
{
    m_RmlView.Ensure();
}

void CGremoryCaseWindow::BindRmlModel(Rml::DataModelConstructor& c, GremoryCaseRmlModel& model)
{
    c.Bind("text_px", &model.textPx);
    c.Bind("title", &model.title);
    c.Bind("exit_tooltip", &model.exitTooltip);
    c.Bind("hint_text", &model.hintText);
    c.Bind("tab_char_label", &model.tabCharLabel);
    c.Bind("tab_acct_label", &model.tabAcctLabel);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("empty_text", &model.emptyText);
    c.Bind("active_tab", &model.activeTab);

    auto row = c.RegisterStruct<GremoryCaseUiRow>();
    row.RegisterMember("id", &GremoryCaseUiRow::id);
    row.RegisterMember("name", &GremoryCaseUiRow::name);
    row.RegisterMember("meta", &GremoryCaseUiRow::meta);
    c.RegisterArray<std::vector<GremoryCaseUiRow>>();
    c.Bind("items", &model.items);

    c.BindEventCallback("gremory_tab", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (!args.empty())
            m_ActiveTab = args[0].Get<int>() == 1 ? 1 : 0;
    });
    c.BindEventCallback("gremory_claim", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (!args.empty())
            m_PendingClaimId = args[0].Get<int>();
    });
    c.BindEventCallback("gremory_exit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingClose = true;
    });
}

void CGremoryCaseWindow::SyncRmlModel()
{
    BuildRmlUi();
    if (!m_RmlView.Document())
        return;

    UI::RmlBridge::SyncDocumentVisibilityInFront(m_RmlView.Document(), IsVisible());
    if (!IsVisible())
        return;

    UI::RmlBridge::SyncNativeTextSize(m_RmlView.Binder());
    auto& binder = m_RmlView.Binder();

    SyncField(binder, &GremoryCaseRmlModel::title, "title", Rml::String("Gremory Case (Alt+K)"));
    SyncField(binder, &GremoryCaseRmlModel::exitTooltip, "exit_tooltip",
              StringUtils::WideToNarrow(I18N::Game::Close388));
    SyncField(binder, &GremoryCaseRmlModel::hintText, "hint_text",
              Rml::String("Event rewards are held temporarily before claiming."));
    SyncField(binder, &GremoryCaseRmlModel::tabCharLabel, "tab_char_label", Rml::String("Character"));
    SyncField(binder, &GremoryCaseRmlModel::tabAcctLabel, "tab_acct_label", Rml::String("Account"));
    SyncField(binder, &GremoryCaseRmlModel::claimLabel, "claim_label", Rml::String("Claim"));
    SyncField(binder, &GremoryCaseRmlModel::emptyText, "empty_text", Rml::String("No unclaimed rewards."));
    SyncField(binder, &GremoryCaseRmlModel::activeTab, "active_tab", m_ActiveTab);

    std::vector<GremoryCaseUiRow> visible;
    for (const auto& item : m_Items)
    {
        if (item.storage == m_ActiveTab)
            visible.push_back({item.id, item.name, item.meta});
    }
    SyncField(binder, &GremoryCaseRmlModel::items, "items", std::move(visible));
}
} // namespace mu::ui::window
