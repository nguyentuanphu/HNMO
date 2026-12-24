#include "stdafx.h"
#include "UI/Windows/EventInventoryWindow.h"

#include "Audio/DSPlaySound.h"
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
#include <cstdio>

namespace mu::ui::window
{
namespace Features = GameLogic::SeasonNine::Features;

namespace
{
constexpr std::int64_t RummyRequestTimeoutMs = 10000;

Rml::String FormatCardLabel(const Features::MuRummyCard& card)
{
    const char colorChar = card.color == 1 ? 'R' : (card.color == 2 ? 'B' : (card.color == 3 ? 'Y' : '?'));
    char buf[16]{};
    std::snprintf(buf, sizeof(buf), "%c%d", colorChar, card.number);
    return buf;
}
} // namespace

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
    m_InFlight = false;
    m_SelectedSlots.clear();
    m_PendingSlots.clear();
    m_PendingRev.reset();
    m_PendingAction = "status";
}

void CEventInventoryWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_InFlight = false;
    m_PendingAction.clear();
    m_PendingSlots.clear();
    m_PendingRev.reset();
}

bool CEventInventoryWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    if (Features::ClassifyF5(data, size) != Features::F5Packet::MuRummyState)
        return false;

    Features::MuRummyState next;
    if (!Features::ParseMuRummyState(Features::PayloadJson(data, size), next))
        return true;

    m_State = std::move(next);
    m_HasState = true;
    m_InFlight = false;

    if (!m_State.active ||
        (m_State.ok && (m_State.action == "match" || m_State.action == "finish" || m_State.action == "start")) ||
        m_State.error == "stale_revision")
    {
        m_SelectedSlots.clear();
    }

    if (!m_State.message.empty() && m_State.action != "status")
        s9::ChatMessage(m_State.message);

    return true;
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

    if (m_InFlight && (s9::SteadyNowMs() - m_RequestStartedMs) >= RummyRequestTimeoutMs)
    {
        m_InFlight = false;
        m_State.message = "Request timed out; click Status to refresh.";
    }

    if (!m_PendingAction.empty() && !m_InFlight)
    {
        const auto packet = Features::BuildMuRummyCommandPacket(m_PendingAction, m_PendingSlots, m_PendingRev);
        m_PendingAction.clear();
        m_PendingSlots.clear();
        m_PendingRev.reset();
        if (s9::SendToGameServer(packet.data(), packet.size()))
        {
            m_InFlight = true;
            m_RequestStartedMs = s9::SteadyNowMs();
        }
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
    c.Bind("inventory_label", &model.inventoryLabel);
    c.Bind("coming_soon_label", &model.comingSoonLabel);
    c.Bind("coming_soon_text", &model.comingSoonText);
    c.Bind("btn_status_label", &model.btnStatusLabel);
    c.Bind("btn_combine_label", &model.btnCombineLabel);
    c.Bind("btn_start_label", &model.btnStartLabel);
    c.Bind("btn_finish_label", &model.btnFinishLabel);
    c.Bind("select_prompt", &model.selectPrompt);
    c.Bind("btn_match_label", &model.btnMatchLabel);
    c.Bind("btn_throw_label", &model.btnThrowLabel);
    c.Bind("rummy_summary", &model.rummySummary);
    c.Bind("status_text", &model.statusText);
    c.Bind("event_enabled", &model.eventEnabled);
    c.Bind("game_active", &model.gameActive);
    c.Bind("in_flight", &model.inFlight);
    c.Bind("can_match", &model.canMatch);
    c.Bind("can_throw", &model.canThrow);

    auto slotRow = c.RegisterStruct<RummySlotUiRow>();
    slotRow.RegisterMember("index", &RummySlotUiRow::index);
    slotRow.RegisterMember("selected", &RummySlotUiRow::selected);
    slotRow.RegisterMember("occupied", &RummySlotUiRow::occupied);
    slotRow.RegisterMember("label", &RummySlotUiRow::label);
    slotRow.RegisterMember("art", &RummySlotUiRow::art);
    c.RegisterArray<std::vector<RummySlotUiRow>>();
    c.Bind("slots", &model.slots);

    c.BindEventCallback("rummy_cmd", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (m_InFlight || !m_PendingAction.empty() || args.empty())
            return;
        const Rml::String sub = args[0].Get<Rml::String>();
        if (sub == "status" || (m_State.enabled && (sub == "combine" || sub == "start" || sub == "finish")))
        {
            m_PendingAction = sub;
            m_PendingSlots.clear();
            m_PendingRev.reset();
        }
    });
    c.BindEventCallback("rummy_toggle", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (m_InFlight || !m_State.enabled || !m_State.active || args.empty())
            return;
        const int idx = args[0].Get<int>();
        if (idx < 1 || idx > static_cast<int>(m_State.hand.size()))
            return;
        const auto it = std::find(m_SelectedSlots.begin(), m_SelectedSlots.end(), idx);
        if (it != m_SelectedSlots.end())
            m_SelectedSlots.erase(it);
        else if (m_SelectedSlots.size() < 3)
            m_SelectedSlots.push_back(idx);
    });
    c.BindEventCallback("rummy_match", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        if (m_InFlight || !m_PendingAction.empty() || !m_State.enabled || !m_State.active || m_SelectedSlots.size() != 3)
            return;
        m_PendingAction = "match";
        m_PendingSlots = m_SelectedSlots;
        m_PendingRev = m_State.rev;
    });
    c.BindEventCallback("rummy_throw", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        if (m_InFlight || !m_PendingAction.empty() || !m_State.enabled || !m_State.active || m_SelectedSlots.size() != 1)
            return;
        m_PendingAction = "throw";
        m_PendingSlots = m_SelectedSlots;
        m_PendingRev = m_State.rev;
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

    SyncField(binder, &EventInventoryRmlModel::title, "title", s9::Text(I18N::Game::S9EventInventoryTitle));
    SyncField(binder, &EventInventoryRmlModel::exitTooltip, "exit_tooltip", s9::Text(I18N::Game::Close388));
    // The event inventory has no server side yet: its part stays disabled ("Coming soon"). MU Rummy is
    // server-authoritative via F5 6C/6D.
    SyncField(binder, &EventInventoryRmlModel::inventoryLabel, "inventory_label",
              s9::Text(I18N::Game::S9EventInventorySection));
    SyncField(binder, &EventInventoryRmlModel::comingSoonLabel, "coming_soon_label", s9::Text(I18N::Game::S9ComingSoon));
    SyncField(binder, &EventInventoryRmlModel::comingSoonText, "coming_soon_text",
              s9::Text(I18N::Game::S9EventInventoryComingSoon));
    SyncField(binder, &EventInventoryRmlModel::hintText, "hint_text", s9::Text(I18N::Game::S9RummyHint));
    SyncField(binder, &EventInventoryRmlModel::btnStatusLabel, "btn_status_label", s9::Text(I18N::Game::S9RummyStatus));
    SyncField(binder, &EventInventoryRmlModel::btnCombineLabel, "btn_combine_label", s9::Text(I18N::Game::S9RummyCombine));
    SyncField(binder, &EventInventoryRmlModel::btnStartLabel, "btn_start_label", s9::Text(I18N::Game::S9RummyStart));
    SyncField(binder, &EventInventoryRmlModel::btnFinishLabel, "btn_finish_label", s9::Text(I18N::Game::S9RummyFinish));
    SyncField(binder, &EventInventoryRmlModel::selectPrompt, "select_prompt", s9::Text(I18N::Game::S9RummySelect));
    SyncField(binder, &EventInventoryRmlModel::btnMatchLabel, "btn_match_label", s9::Text(I18N::Game::S9RummyMatch));
    SyncField(binder, &EventInventoryRmlModel::btnThrowLabel, "btn_throw_label", s9::Text(I18N::Game::S9RummyThrow));

    Rml::String summary;
    if (m_HasState)
    {
        char buf[192]{};
        std::snprintf(buf, sizeof(buf), "Pieces %d/%d | Decks %d | Score %d | Deck %d",
                      m_State.pieces, m_State.requiredPieces, m_State.decks, m_State.score, m_State.deckLeft);
        summary = buf;
    }
    SyncField(binder, &EventInventoryRmlModel::rummySummary, "rummy_summary", std::move(summary));
    SyncField(binder, &EventInventoryRmlModel::statusText, "status_text", m_State.message);
    SyncField(binder, &EventInventoryRmlModel::eventEnabled, "event_enabled", m_State.enabled);
    SyncField(binder, &EventInventoryRmlModel::gameActive, "game_active", m_State.active);
    SyncField(binder, &EventInventoryRmlModel::inFlight, "in_flight", m_InFlight);
    SyncField(binder, &EventInventoryRmlModel::canMatch, "can_match",
              !m_InFlight && m_State.enabled && m_State.active && m_SelectedSlots.size() == 3);
    SyncField(binder, &EventInventoryRmlModel::canThrow, "can_throw",
              !m_InFlight && m_State.enabled && m_State.active && m_SelectedSlots.size() == 1);

    std::vector<RummySlotUiRow> rows;
    rows.reserve(5);
    for (int i = 1; i <= 5; ++i)
    {
        const std::size_t handIdx = static_cast<std::size_t>(i - 1);
        const bool occupied = m_HasState && m_State.active && handIdx < m_State.hand.size();
        const bool selected = occupied && std::find(m_SelectedSlots.begin(), m_SelectedSlots.end(), i) != m_SelectedSlots.end();
        Rml::String label = occupied ? FormatCardLabel(m_State.hand[handIdx]) : Rml::String("#" + std::to_string(i));
        // The card's picture in themes that have one: "card-<number> card-<R|B|Y>".
        Rml::String art = occupied ? "card-" + std::to_string(m_State.hand[handIdx].number) + " card-" + label.substr(0, 1)
                                   : Rml::String{};
        rows.push_back({i, selected, occupied, std::move(label), std::move(art)});
    }
    SyncField(binder, &EventInventoryRmlModel::slots, "slots", std::move(rows));
}
} // namespace mu::ui::window
