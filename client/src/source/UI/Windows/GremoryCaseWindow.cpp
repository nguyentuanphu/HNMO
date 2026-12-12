#include "stdafx.h"
#include "UI/Windows/GremoryCaseWindow.h"

#include "Audio/DSPlaySound.h"
#include "I18N/All.h"
#include "UI/Core/WindowManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlNativeTextSize.h"
#include "UI/RmlBridge/RmlPointer.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "UI/Windows/S9FeatureShared.h"

#include <RmlUi/Core/ElementDocument.h>

#include <algorithm>
#include <cstring>

namespace mu::ui::window
{
namespace Features = GameLogic::SeasonNine::Features;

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
    m_PendingClaimId.clear();
    // Every open asks the server again: the rows are only ever the server's.
    m_PendingRefresh = true;
}

void CGremoryCaseWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_PendingClaimId.clear();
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

bool CGremoryCaseWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    const auto kind = Features::ClassifyF5(data, size);
    if (kind != Features::F5Packet::GremoryList && kind != Features::F5Packet::GremoryClaimResult &&
        kind != Features::F5Packet::GremoryNotice)
        return false;

    const std::size_t declared = (static_cast<std::size_t>(data[1]) << 8) | data[2];
    const auto json = Features::PayloadJson(data, std::min(size, declared));
    if (kind == Features::F5Packet::GremoryList)
    {
        Features::GremoryList list;
        if (Features::ParseGremoryList(json, list))
            m_Model.OnList(list);
    }
    else if (kind == Features::F5Packet::GremoryClaimResult)
    {
        Features::GremoryClaimResult result;
        if (Features::ParseGremoryClaimResult(json, result))
        {
            m_Model.OnClaimResult(result);
            if (!result.message.empty())
                s9::ChatMessage(result.message);
            else if (!result.ok)
                s9::ChatMessage(s9::Text(I18N::Game::S9GremoryClaimFailed));
        }
    }
    else
    {
        Features::GremoryNotice notice;
        if (Features::ParseGremoryNotice(json, notice))
        {
            s9::ChatMessage(notice.message);
            if (IsVisible())
                m_PendingRefresh = true;
        }
    }
    return true;
}

void CGremoryCaseWindow::Refresh()
{
    m_Model.BeginRefresh();
    const auto packet = Features::BuildGremoryListRequest();
    s9::SendToGameServer(packet.data(), packet.size());
}

void CGremoryCaseWindow::Claim(const Rml::String& id)
{
    const auto packet = m_Model.BeginClaim(id, s9::SteadyNowMs(), s9::UtcNowMs());
    if (packet)
        s9::SendToGameServer(packet->data(), packet->size());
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

    if (m_Model.Tick(s9::SteadyNowMs()))
    {
        // No answer in time: the buttons come back and the list is asked again.
        s9::ChatMessage(s9::Text(I18N::Game::S9GremoryClaimTimeout));
        m_PendingRefresh = true;
    }

    if (m_PendingRefresh)
    {
        m_PendingRefresh = false;
        Refresh();
    }

    if (!m_PendingClaimId.empty())
    {
        const Rml::String id = m_PendingClaimId;
        m_PendingClaimId.clear();
        Claim(id);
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
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("empty_text", &model.emptyText);
    c.Bind("active_tab", &model.activeTab);

    auto row = c.RegisterStruct<GremoryCaseUiRow>();
    row.RegisterMember("id", &GremoryCaseUiRow::id);
    row.RegisterMember("name", &GremoryCaseUiRow::name);
    row.RegisterMember("meta", &GremoryCaseUiRow::meta);
    row.RegisterMember("claim_label", &GremoryCaseUiRow::claimLabel);
    row.RegisterMember("disabled", &GremoryCaseUiRow::disabled);
    c.RegisterArray<std::vector<GremoryCaseUiRow>>();
    c.Bind("items", &model.items);

    c.BindEventCallback("gremory_tab", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (!args.empty())
            m_ActiveTab = args[0].Get<int>() == 1 ? 1 : 0;
    });
    c.BindEventCallback("gremory_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingRefresh = true;
    });
    c.BindEventCallback("gremory_claim", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (!args.empty())
            m_PendingClaimId = args[0].Get<Rml::String>();
    });
    c.BindEventCallback("gremory_exit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingClose = true;
    });
}

Rml::String CGremoryCaseWindow::StatusText() const
{
    switch (m_Model.Status())
    {
    case Features::GremoryStatus::Loading:
        return s9::Text(I18N::Game::S9Loading);
    case Features::GremoryStatus::LoadFailed:
        return m_Model.StatusMessage().empty() ? s9::Text(I18N::Game::S9GremoryLoadFailed) : m_Model.StatusMessage();
    case Features::GremoryStatus::ClaimFailed:
        return m_Model.StatusMessage().empty() ? s9::Text(I18N::Game::S9GremoryClaimFailed) : m_Model.StatusMessage();
    case Features::GremoryStatus::ClaimTimeout:
        return s9::Text(I18N::Game::S9GremoryClaimTimeout);
    default:
        return {};
    }
}

Rml::String CGremoryCaseWindow::MetaOf(const Features::GremoryReward& reward, std::int64_t nowUtcMs) const
{
    const bool vi = std::strcmp(I18N::GetCurrentLocale(), "vi") == 0;
    Rml::String meta = vi && !reward.sourceVi.empty() ? reward.sourceVi : reward.sourceEn;
    const auto expiry = Features::GremoryExpiryOf(reward.expiresAtUtc, nowUtcMs);
    Rml::String when;
    if (!expiry.hasExpiry)
        when = s9::Text(I18N::Game::S9GremoryNoExpiry);
    else if (expiry.expired)
        when = s9::Text(I18N::Game::S9GremoryExpired);
    else if (expiry.days > 0)
        when = s9::Format(I18N::Game::S9GremoryDaysLeft, expiry.days, expiry.hours);
    else if (expiry.hours > 0)
        when = s9::Format(I18N::Game::S9GremoryHoursLeft, expiry.hours, expiry.minutes);
    else
        when = s9::Format(I18N::Game::S9GremoryMinutesLeft, expiry.minutes);
    meta += meta.empty() ? when : " - " + when;
    if (reward.bound)
        meta += " - " + s9::Text(I18N::Game::S9GremoryBound);
    return meta;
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

    SyncField(binder, &GremoryCaseRmlModel::title, "title", s9::Text(I18N::Game::S9GremoryTitle));
    SyncField(binder, &GremoryCaseRmlModel::exitTooltip, "exit_tooltip", s9::Text(I18N::Game::Close388));
    SyncField(binder, &GremoryCaseRmlModel::hintText, "hint_text", s9::Text(I18N::Game::S9GremoryHint));
    SyncField(binder, &GremoryCaseRmlModel::tabCharLabel, "tab_char_label", s9::Text(I18N::Game::S9GremoryCharacter));
    SyncField(binder, &GremoryCaseRmlModel::tabAcctLabel, "tab_acct_label", s9::Text(I18N::Game::S9GremoryAccount));
    SyncField(binder, &GremoryCaseRmlModel::refreshLabel, "refresh_label", s9::Text(I18N::Game::S9GremoryRefresh));
    SyncField(binder, &GremoryCaseRmlModel::statusText, "status_text", StatusText());
    SyncField(binder, &GremoryCaseRmlModel::emptyText, "empty_text",
              m_Model.IsLoading() ? Rml::String() : s9::Text(I18N::Game::S9GremoryEmpty));
    SyncField(binder, &GremoryCaseRmlModel::activeTab, "active_tab", m_ActiveTab);

    const auto nowUtc = s9::UtcNowMs();
    const Rml::String claim = s9::Text(I18N::Game::S9GremoryClaim);
    const Rml::String claiming = s9::Text(I18N::Game::S9GremoryClaiming);
    std::vector<GremoryCaseUiRow> visible;
    for (const auto* reward : m_Model.RewardsOf(m_ActiveTab == 1))
    {
        const bool pending = m_Model.PendingClaim() == reward->id;
        const Rml::String name = reward->level > 0 ? reward->name + " +" + std::to_string(reward->level) : reward->name;
        // A reward whose expiry has passed can't be claimed (the server would answer "gone").
        const bool disabled = m_Model.IsClaiming() || !Features::IsGremoryClaimable(*reward, nowUtc);
        visible.push_back({reward->id, name, MetaOf(*reward, nowUtc), pending ? claiming : claim, disabled});
    }
    SyncField(binder, &GremoryCaseRmlModel::items, "items", std::move(visible));
}
} // namespace mu::ui::window
