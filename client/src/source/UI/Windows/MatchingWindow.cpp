#include "stdafx.h"
#include "UI/Windows/MatchingWindow.h"

#include "Audio/DSPlaySound.h"
#include "Engine/Object/ZzzCharacter.h"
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
#include <charconv>

namespace mu::ui::window
{
namespace Features = GameLogic::SeasonNine::Features;

namespace
{
std::optional<int> ParseLevel(const Rml::String& text)
{
    int value = 0;
    const auto* begin = text.data();
    const auto* end = text.data() + text.size();
    while (begin != end && *begin == ' ')
        ++begin;
    const auto [ptr, ec] = std::from_chars(begin, end, value);
    if (ec != std::errc() || ptr == begin)
        return std::nullopt;
    return value;
}

int HeroLevel()
{
    return CharacterAttribute != nullptr ? std::max<int>(1, CharacterAttribute->Level) : 1;
}
} // namespace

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
    m_Status.clear();
    auto& model = m_RmlView.GetModel();
    const int level = HeroLevel();
    model.minLevel = std::to_string(std::max(1, level - 50));
    model.maxLevel = std::to_string(level + 50);
    m_RmlView.MarkDirty("min_level");
    m_RmlView.MarkDirty("max_level");
    Features::MatchingCommand list;
    list.action = "list";
    list.q = model.query;
    m_PendingCommands.push_back(std::move(list));
}

void CMatchingWindow::ClosingProcess()
{
    m_PendingClose = false;
    m_PendingCommands.clear();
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

bool CMatchingWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    const auto kind = Features::ClassifyF5(data, size);
    if (kind != Features::F5Packet::MatchingState && kind != Features::F5Packet::MatchingNotice)
        return false;

    const std::size_t declared = (static_cast<std::size_t>(data[1]) << 8) | data[2];
    const auto json = Features::PayloadJson(data, std::min(size, declared));
    if (kind == Features::F5Packet::MatchingState)
    {
        Features::MatchingState state;
        if (!Features::ParseMatchingState(json, state) || state.guild != (m_ActiveTab == 1))
            return true;
        // Success only as the server says it.
        if (state.ok && state.action == "post")
            s9::ChatMessage(s9::Text(I18N::Game::S9MatchingPosted));
        if (!state.ok && !state.message.empty())
            s9::ChatMessage(state.message);
        m_Status = state.ok ? Rml::String() : state.message;
        m_State = std::move(state);
    }
    else
    {
        Features::MatchingNotice notice;
        if (Features::ParseMatchingNotice(json, notice))
        {
            s9::ChatMessage(notice.message);
            if (IsVisible())
            {
                Features::MatchingCommand list;
                list.action = "list";
                list.q = m_RmlView.GetModel().query;
                m_PendingCommands.push_back(std::move(list));
            }
        }
    }
    return true;
}

void CMatchingWindow::Send(Features::MatchingCommand command)
{
    command.guild = m_ActiveTab == 1;
    const auto packet = Features::BuildMatchingCommandPacket(command);
    s9::SendToGameServer(packet.data(), packet.size());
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

    if (!m_PendingCommands.empty())
    {
        auto commands = std::move(m_PendingCommands);
        m_PendingCommands.clear();
        for (auto& command : commands)
            Send(std::move(command));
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
    c.Bind("search_label", &model.searchLabel);
    c.Bind("search_button", &model.searchButton);
    c.Bind("listing_title_label", &model.listingTitleLabel);
    c.Bind("level_label", &model.levelLabel);
    c.Bind("post_label", &model.postLabel);
    c.Bind("own_text", &model.ownText);
    c.Bind("remove_label", &model.removeLabel);
    c.Bind("no_requests_text", &model.noRequestsText);
    c.Bind("accept_label", &model.acceptLabel);
    c.Bind("decline_label", &model.declineLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("empty_text", &model.emptyText);
    c.Bind("query", &model.query);
    c.Bind("post_title", &model.postTitle);
    c.Bind("min_level", &model.minLevel);
    c.Bind("max_level", &model.maxLevel);
    c.Bind("active_tab", &model.activeTab);
    c.Bind("has_own_listing", &model.hasOwnListing);

    auto row = c.RegisterStruct<MatchingUiRow>();
    row.RegisterMember("id", &MatchingUiRow::id);
    row.RegisterMember("title", &MatchingUiRow::title);
    row.RegisterMember("meta", &MatchingUiRow::meta);
    row.RegisterMember("action", &MatchingUiRow::action);
    row.RegisterMember("action_label", &MatchingUiRow::actionLabel);
    c.RegisterArray<std::vector<MatchingUiRow>>();
    c.Bind("listings", &model.listings);

    auto applicant = c.RegisterStruct<MatchingApplicantUiRow>();
    applicant.RegisterMember("name", &MatchingApplicantUiRow::name);
    applicant.RegisterMember("meta", &MatchingApplicantUiRow::meta);
    c.RegisterArray<std::vector<MatchingApplicantUiRow>>();
    c.Bind("applicants", &model.applicants);

    const auto list = [this]()
    {
        Features::MatchingCommand command;
        command.action = "list";
        command.q = m_RmlView.GetModel().query;
        m_PendingCommands.push_back(std::move(command));
    };
    c.BindEventCallback("matching_tab", [this, list](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (args.empty())
            return;
        m_ActiveTab = args[0].Get<int>() == 1 ? 1 : 0;
        m_State.reset();
        m_Status.clear();
        list();
    });
    c.BindEventCallback("matching_search", [list](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        list();
    });
    c.BindEventCallback("matching_post", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        const auto& m = m_RmlView.GetModel();
        Features::MatchingCommand command;
        command.action = "post";
        command.title = m.postTitle;
        command.minLevel = ParseLevel(m.minLevel).value_or(1);
        command.maxLevel = ParseLevel(m.maxLevel).value_or(1000);
        // The listing counts as posted only when the server's state says so.
        m_PendingCommands.push_back(std::move(command));
    });
    c.BindEventCallback("matching_remove", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
    {
        m_PendingCommands.push_back({"remove"});
    });
    c.BindEventCallback("matching_row", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (args.size() < 2)
            return;
        const Rml::String action = args[0].Get<Rml::String>();
        Features::MatchingCommand command;
        if (action == "join")
        {
            command.action = "join";
            command.id = args[1].Get<int>();
        }
        else if (action == "cancel")
        {
            command.action = "cancel";
        }
        else
        {
            return;
        }
        m_PendingCommands.push_back(std::move(command));
    });
    c.BindEventCallback("matching_answer", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
    {
        if (args.size() < 2)
            return;
        Features::MatchingCommand command;
        command.action = args[0].Get<int>() == 1 ? "accept" : "reject";
        command.name = args[1].Get<Rml::String>();
        m_PendingCommands.push_back(std::move(command));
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

    SyncField(binder, &MatchingRmlModel::title, "title", s9::Text(I18N::Game::S9MatchingTitle));
    SyncField(binder, &MatchingRmlModel::exitTooltip, "exit_tooltip", s9::Text(I18N::Game::Close388));
    SyncField(binder, &MatchingRmlModel::tabPartyLabel, "tab_party_label", s9::Text(I18N::Game::S9MatchingPartyTab));
    SyncField(binder, &MatchingRmlModel::tabGuildLabel, "tab_guild_label", s9::Text(I18N::Game::S9MatchingGuildTab));
    SyncField(binder, &MatchingRmlModel::searchLabel, "search_label", s9::Text(I18N::Game::S9MatchingSearchLabel));
    SyncField(binder, &MatchingRmlModel::searchButton, "search_button", s9::Text(I18N::Game::S9Search));
    SyncField(binder, &MatchingRmlModel::listingTitleLabel, "listing_title_label",
              s9::Text(I18N::Game::S9MatchingListingTitleLabel));
    SyncField(binder, &MatchingRmlModel::levelLabel, "level_label", s9::Text(I18N::Game::S9MatchingLevelLabel));
    SyncField(binder, &MatchingRmlModel::postLabel, "post_label", s9::Text(I18N::Game::S9MatchingPost));
    SyncField(binder, &MatchingRmlModel::ownText, "own_text", s9::Text(I18N::Game::S9MatchingOwnListing));
    SyncField(binder, &MatchingRmlModel::removeLabel, "remove_label", s9::Text(I18N::Game::S9MatchingRemove));
    SyncField(binder, &MatchingRmlModel::noRequestsText, "no_requests_text", s9::Text(I18N::Game::S9MatchingNoRequests));
    SyncField(binder, &MatchingRmlModel::acceptLabel, "accept_label", s9::Text(I18N::Game::S9MatchingAccept));
    SyncField(binder, &MatchingRmlModel::declineLabel, "decline_label", s9::Text(I18N::Game::S9MatchingDecline));
    SyncField(binder, &MatchingRmlModel::statusText, "status_text", m_Status);
    SyncField(binder, &MatchingRmlModel::emptyText, "empty_text",
              m_State ? s9::Text(I18N::Game::S9MatchingEmpty) : s9::Text(I18N::Game::S9Loading));
    SyncField(binder, &MatchingRmlModel::activeTab, "active_tab", m_ActiveTab);
    SyncField(binder, &MatchingRmlModel::hasOwnListing, "has_own_listing", m_State && m_State->myListingId.has_value());

    std::vector<MatchingUiRow> rows;
    std::vector<MatchingApplicantUiRow> applicants;
    if (m_State)
    {
        const bool party = !m_State->guild;
        for (const auto& listing : m_State->listings)
        {
            Rml::String meta = listing.guild.empty() ? Rml::String() : listing.guild + " - ";
            meta += listing.leader + " - Lv " + std::to_string(listing.minLevel) + "-" + std::to_string(listing.maxLevel);
            if (party)
                meta += " - " + Features::PartySizeText(listing);
            MatchingUiRow row{listing.id, listing.title, meta, "join", s9::Text(I18N::Game::S9MatchingJoin)};
            if (listing.mine)
            {
                row.action = "mine";
                row.actionLabel = s9::Text(I18N::Game::S9MatchingYours);
            }
            else if (m_State->myApplication == listing.id)
            {
                row.action = "cancel";
                row.actionLabel = s9::Text(I18N::Game::S9MatchingCancelRequest);
            }
            rows.push_back(std::move(row));
        }
        for (const auto& applicant : m_State->applicants)
        {
            Rml::String meta = "Lv " + std::to_string(applicant.level);
            if (!applicant.characterClass.empty())
                meta += " - " + applicant.characterClass;
            applicants.push_back({applicant.name, meta});
        }
    }
    SyncField(binder, &MatchingRmlModel::listings, "listings", std::move(rows));
    SyncField(binder, &MatchingRmlModel::applicants, "applicants", std::move(applicants));
}
} // namespace mu::ui::window
