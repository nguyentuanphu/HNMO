#include "stdafx.h"
#include "UI/Windows/MatchingWindow.h"

#include "Audio/DSPlaySound.h"
#include "Core/Utilities/StringUtils.h"
#include "Engine/Object/ZzzCharacter.h"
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
CMatchingWindow::CMatchingWindow() = default;

CMatchingWindow::~CMatchingWindow()
{
    Release();
}

bool CMatchingWindow::Create(CManager* pNewUIMng)
{
    if (pNewUIMng == nullptr)
        return false;
    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(INTERFACE_MATCHING, this);
    BuildRmlUi();
    Show(false);
    return true;
}

void CMatchingWindow::Release()
{
    if (m_pNewUIMng != nullptr)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = nullptr;
    }
    m_RmlView.Release();
}

void CMatchingWindow::OpenningProcess()
{
    m_PendingClose = false;
    m_PendingPost = false;
}

void CMatchingWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_PendingPost = false;
}

bool CMatchingWindow::UpdateMouseEvent()
{
    return !IsVisible() || !UI::RmlBridge::IsPointerOver(m_RmlView.Document());
}

bool CMatchingWindow::UpdateKeyEvent()
{
    if (IsVisible() && IsPress(VK_ESCAPE))
    {
        g_pNewUISystem->Hide(INTERFACE_MATCHING);
        PlayBuffer(SOUND_CLICK01);
        return false;
    }
    return true;
}

bool CMatchingWindow::Update()
{
    if (m_PendingClose)
    {
        m_PendingClose = false;
        if (IsVisible())
        {
            g_pNewUISystem->Hide(INTERFACE_MATCHING);
            PlayBuffer(SOUND_CLICK01);
        }
        return true;
    }

    if (m_PendingPost)
    {
        m_PendingPost = false;
        const Rml::String leader = (Hero != nullptr && Hero->ID[0] != L'\0')
            ? StringUtils::WideToNarrow(Hero->ID)
            : "Hero";
        const int level = CharacterAttribute != nullptr ? std::max<int>(1, CharacterAttribute->Level) : 1;
        m_Listings.erase(std::remove_if(m_Listings.begin(), m_Listings.end(),
                                        [this, &leader](const Listing& entry)
                                        { return entry.kind == m_ActiveTab && entry.leader == leader; }),
                         m_Listings.end());
        m_Listings.insert(m_Listings.begin(),
                          {m_ActiveTab, leader,
                           m_ActiveTab == 0 ? "Hunting / Leveling Party" : "Recruiting Active Members", level});
        if (g_pChatListBox != nullptr)
            g_pChatListBox->AddText(L"", L"Posted matching listing.", TYPE_SYSTEM_MESSAGE);
    }

    SyncRmlModel();
    return true;
}

bool CMatchingWindow::Render()
{
    return true;
}

void CMatchingWindow::BuildRmlUi()
{
    m_RmlView.Ensure();
}

void CMatchingWindow::BindRmlModel(Rml::DataModelConstructor& c, MatchingRmlModel& model)
{
    c.Bind("text_px", &model.textPx);
    c.Bind("title", &model.title);
    c.Bind("exit_tooltip", &model.exitTooltip);
    c.Bind("tab_party_label", &model.tabPartyLabel);
    c.Bind("tab_guild_label", &model.tabGuildLabel);
    c.Bind("post_label", &model.postLabel);
    c.Bind("empty_text", &model.emptyText);
    c.Bind("query", &model.query);
    c.Bind("active_tab", &model.activeTab);

    auto row = c.RegisterStruct<MatchingUiRow>();
    row.RegisterMember("title", &MatchingUiRow::title);
    row.RegisterMember("meta", &MatchingUiRow::meta);
    c.RegisterArray<std::vector<MatchingUiRow>>();
    c.Bind("listings", &model.listings);

    c.BindEventCallback("matching_tab", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (!args.empty())
            m_ActiveTab = args[0].Get<int>() == 1 ? 1 : 0;
    });
    c.BindEventCallback("matching_post", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingPost = true;
    });
    c.BindEventCallback("matching_exit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingClose = true;
    });
}

void CMatchingWindow::SyncRmlModel()
{
    BuildRmlUi();
    if (!m_RmlView.Document())
        return;

    UI::RmlBridge::SyncDocumentVisibilityInFront(m_RmlView.Document(), IsVisible());
    if (!IsVisible())
        return;

    UI::RmlBridge::SyncNativeTextSize(m_RmlView.Binder());
    auto& binder = m_RmlView.Binder();

    SyncField(binder, &MatchingRmlModel::title, "title", Rml::String("Party / Guild Matching"));
    SyncField(binder, &MatchingRmlModel::exitTooltip, "exit_tooltip",
              StringUtils::WideToNarrow(I18N::Game::Close388));
    SyncField(binder, &MatchingRmlModel::tabPartyLabel, "tab_party_label", Rml::String("Party"));
    SyncField(binder, &MatchingRmlModel::tabGuildLabel, "tab_guild_label", Rml::String("Guild"));
    SyncField(binder, &MatchingRmlModel::postLabel, "post_label", Rml::String("Post"));
    SyncField(binder, &MatchingRmlModel::emptyText, "empty_text", Rml::String("No matching listings."));
    SyncField(binder, &MatchingRmlModel::activeTab, "active_tab", m_ActiveTab);

    const Rml::String filter = LowerString(m_RmlView.GetModel().query);
    std::vector<MatchingUiRow> filtered;
    for (const auto& entry : m_Listings)
    {
        if (entry.kind != m_ActiveTab)
            continue;
        if (!filter.empty() && LowerString(entry.title).find(filter) == Rml::String::npos &&
            LowerString(entry.leader).find(filter) == Rml::String::npos)
            continue;
        filtered.push_back({entry.title, entry.leader + " (Lv " + std::to_string(entry.minLevel) + ")"});
    }
    SyncField(binder, &MatchingRmlModel::listings, "listings", std::move(filtered));
}
} // namespace mu::ui::window
