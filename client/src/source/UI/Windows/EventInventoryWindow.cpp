#include "stdafx.h"
#include "UI/Windows/EventInventoryWindow.h"

#include "Audio/DSPlaySound.h"
#include "Core/Utilities/StringUtils.h"
#include "Engine/Object/ZzzCharacter.h"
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

namespace mu::ui::window
{
CEventInventoryWindow::CEventInventoryWindow() = default;

CEventInventoryWindow::~CEventInventoryWindow()
{
    Release();
}

bool CEventInventoryWindow::Create(CManager* pNewUIMng)
{
    if (pNewUIMng == nullptr)
        return false;
    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(INTERFACE_EVENT_INVENTORY, this);
    BuildRmlUi();
    Show(false);
    return true;
}

void CEventInventoryWindow::Release()
{
    if (m_pNewUIMng != nullptr)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = nullptr;
    }
    m_RmlView.Release();
}

void CEventInventoryWindow::OpenningProcess()
{
    m_PendingClose = false;
    m_PendingCommand.clear();
}

void CEventInventoryWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_PendingCommand.clear();
}

bool CEventInventoryWindow::UpdateMouseEvent()
{
    return !IsVisible() || !UI::RmlBridge::IsPointerOver(m_RmlView.Document());
}

bool CEventInventoryWindow::UpdateKeyEvent()
{
    if (IsVisible() && IsPress(VK_ESCAPE))
    {
        g_pNewUISystem->Hide(INTERFACE_EVENT_INVENTORY);
        PlayBuffer(SOUND_CLICK01);
        return false;
    }
    return true;
}

bool CEventInventoryWindow::Update()
{
    if (m_PendingClose)
    {
        m_PendingClose = false;
        if (IsVisible())
        {
            g_pNewUISystem->Hide(INTERFACE_EVENT_INVENTORY);
            PlayBuffer(SOUND_CLICK01);
        }
        return true;
    }

    if (!m_PendingCommand.empty())
    {
        const std::wstring wideCmd = StringUtils::NarrowToWide(m_PendingCommand.c_str());
        m_PendingCommand.clear();
        if (SocketClient != nullptr && Hero != nullptr)
            SocketClient->ToGameServer()->SendPublicChatMessage(MU_C16(Hero->ID), MU_C16(wideCmd.c_str()));
    }

    SyncRmlModel();
    return true;
}

bool CEventInventoryWindow::Render()
{
    return true;
}

void CEventInventoryWindow::BuildRmlUi()
{
    m_RmlView.Ensure();
}

void CEventInventoryWindow::BindRmlModel(Rml::DataModelConstructor& c, EventInventoryRmlModel& model)
{
    c.Bind("text_px", &model.textPx);
    c.Bind("title", &model.title);
    c.Bind("exit_tooltip", &model.exitTooltip);
    c.Bind("hint_text", &model.hintText);
    c.Bind("btn_status_label", &model.btnStatusLabel);
    c.Bind("btn_combine_label", &model.btnCombineLabel);
    c.Bind("btn_start_label", &model.btnStartLabel);
    c.Bind("btn_finish_label", &model.btnFinishLabel);
    c.Bind("select_prompt", &model.selectPrompt);
    c.Bind("btn_match_label", &model.btnMatchLabel);
    c.Bind("can_match", &model.canMatch);

    auto slotRow = c.RegisterStruct<RummySlotUiRow>();
    slotRow.RegisterMember("index", &RummySlotUiRow::index);
    slotRow.RegisterMember("selected", &RummySlotUiRow::selected);
    c.RegisterArray<std::vector<RummySlotUiRow>>();
    c.Bind("slots", &model.slots);

    c.BindEventCallback("rummy_cmd", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (!args.empty())
        {
            const Rml::String sub = args[0].Get<Rml::String>();
            if (sub == "status" || sub == "combine" || sub == "start" || sub == "finish")
                m_PendingCommand = "/rummy " + sub;
        }
    });
    c.BindEventCallback("rummy_toggle", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (args.empty())
            return;
        const int idx = args[0].Get<int>();
        if (idx < 1 || idx > 5)
            return;
        const auto it = std::find(m_SelectedSlots.begin(), m_SelectedSlots.end(), idx);
        if (it != m_SelectedSlots.end())
            m_SelectedSlots.erase(it);
        else if (m_SelectedSlots.size() < 3)
            m_SelectedSlots.push_back(idx);
    });
    c.BindEventCallback("rummy_match", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        if (m_SelectedSlots.size() == 3)
        {
            m_PendingCommand = "/rummy match " + std::to_string(m_SelectedSlots[0]) + " " +
                               std::to_string(m_SelectedSlots[1]) + " " + std::to_string(m_SelectedSlots[2]);
            m_SelectedSlots.clear();
        }
    });
    c.BindEventCallback("event_inventory_exit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingClose = true;
    });
}

void CEventInventoryWindow::SyncRmlModel()
{
    BuildRmlUi();
    if (!m_RmlView.Document())
        return;

    UI::RmlBridge::SyncDocumentVisibilityInFront(m_RmlView.Document(), IsVisible());
    if (!IsVisible())
        return;

    UI::RmlBridge::SyncNativeTextSize(m_RmlView.Binder());
    auto& binder = m_RmlView.Binder();

    SyncField(binder, &EventInventoryRmlModel::title, "title", Rml::String("Event Inventory & MU Rummy"));
    SyncField(binder, &EventInventoryRmlModel::exitTooltip, "exit_tooltip",
              StringUtils::WideToNarrow(I18N::Game::Close388));
    SyncField(binder, &EventInventoryRmlModel::hintText, "hint_text",
              Rml::String("Combine Card Pieces and play MU Rummy via /rummy commands."));
    SyncField(binder, &EventInventoryRmlModel::btnStatusLabel, "btn_status_label", Rml::String("Status"));
    SyncField(binder, &EventInventoryRmlModel::btnCombineLabel, "btn_combine_label", Rml::String("Combine"));
    SyncField(binder, &EventInventoryRmlModel::btnStartLabel, "btn_start_label", Rml::String("Start"));
    SyncField(binder, &EventInventoryRmlModel::btnFinishLabel, "btn_finish_label", Rml::String("Finish"));
    SyncField(binder, &EventInventoryRmlModel::selectPrompt, "select_prompt", Rml::String("Hand slots (pick 3):"));
    SyncField(binder, &EventInventoryRmlModel::btnMatchLabel, "btn_match_label", Rml::String("Match 3 Cards"));
    SyncField(binder, &EventInventoryRmlModel::canMatch, "can_match", m_SelectedSlots.size() == 3);

    std::vector<RummySlotUiRow> rows;
    rows.reserve(5);
    for (int i = 1; i <= 5; ++i)
    {
        const bool selected = std::find(m_SelectedSlots.begin(), m_SelectedSlots.end(), i) != m_SelectedSlots.end();
        rows.push_back({i, selected});
    }
    SyncField(binder, &EventInventoryRmlModel::slots, "slots", std::move(rows));
}
} // namespace mu::ui::window
