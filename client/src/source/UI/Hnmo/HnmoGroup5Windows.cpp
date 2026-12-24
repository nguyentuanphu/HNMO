#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup5Windows.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <cstdlib>
#include <string>

namespace mu::ui::hnmo
{
namespace
{
void RegisterCommunityLine(Rml::DataModelConstructor& c)
{
    auto s = c.RegisterStruct<CommunityLineItem>();
    s.RegisterMember("line", &CommunityLineItem::line);
    c.RegisterArray<std::vector<CommunityLineItem>>();
}
} // namespace

CHnmoCommunityWindow& CHnmoCommunityWindow::Instance()
{
    static CHnmoCommunityWindow s_instance;
    return s_instance;
}

void CHnmoCommunityWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoCommunityRequest();
}

void CHnmoCommunityWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoCommunityWindow::BindModel(Rml::DataModelConstructor& c, CommunityRmlModel& model)
{
    RegisterCommunityLine(c);
    auto evStruct = c.RegisterStruct<CommunityEventItem>();
    evStruct.RegisterMember("title", &CommunityEventItem::title);
    evStruct.RegisterMember("description", &CommunityEventItem::description);
    evStruct.RegisterMember("when", &CommunityEventItem::when);
    evStruct.RegisterMember("status", &CommunityEventItem::status);
    evStruct.RegisterMember("done", &CommunityEventItem::done);
    c.RegisterArray<std::vector<CommunityEventItem>>();

    c.Bind("title", &model.title);
    c.Bind("loading", &model.loading);
    c.Bind("discord_on", &model.discordOn);
    c.Bind("can_link", &model.canLink);
    c.Bind("can_claim_discord", &model.canClaimDiscord);
    c.Bind("has_discord_url", &model.hasDiscordUrl);
    c.Bind("discord_done", &model.discordDone);
    c.Bind("discord_code", &model.discordCode);
    c.Bind("off", &model.off);
    c.Bind("off_label", &model.offLabel);
    c.Bind("can_zalo", &model.canZalo);
    c.Bind("has_zalo_url", &model.hasZaloUrl);
    c.Bind("zalo_done", &model.zaloDone);
    c.Bind("zalo_code", &model.zaloCode);
    c.Bind("zalo_input", &model.zaloInput);
    c.Bind("zalo_placeholder", &model.zaloPlaceholder);
    c.Bind("zalo_on", &model.zaloOn);
    c.Bind("no_events", &model.noEvents);
    c.Bind("has_code_events", &model.hasCodeEvents);
    c.Bind("has_owed", &model.hasOwed);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("discord_head", &model.discordHead);
    c.Bind("discord_text", &model.discordText);
    c.Bind("link_label", &model.linkLabel);
    c.Bind("take_label", &model.takeLabel);
    c.Bind("open_discord_label", &model.openDiscordLabel);
    c.Bind("zalo_head", &model.zaloHead);
    c.Bind("zalo_text", &model.zaloText);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("open_zalo_label", &model.openZaloLabel);
    c.Bind("events_head", &model.eventsHead);
    c.Bind("no_events_label", &model.noEventsLabel);
    c.Bind("code_input", &model.codeInput);
    c.Bind("code_placeholder", &model.codePlaceholder);
    c.Bind("enter_label", &model.enterLabel);
    c.Bind("owed_head", &model.owedHead);
    c.Bind("gift_label", &model.giftLabel);
    c.Bind("share_label", &model.shareLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("hint_text", &model.hintText);
    c.Bind("events", &model.events);
    c.Bind("owed", &model.owed);

    c.BindEventCallback("cm_gift", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        Close();
        CHnmoGiftCodesWindow::Instance().Open();
    });
    c.BindEventCallback("cm_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoCommunityAction(HnmoCommunityActionType::ClaimRewards, u"");
    });
    c.BindEventCallback("cm_code", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
        {
            const std::u16string code = Utf8ToU16(m_View.Binder().GetModel().codeInput);
            SocketClient->ToGameServer()->SendHnmoCommunityAction(HnmoCommunityActionType::EnterCode, code.c_str());
        }
    });
    c.BindEventCallback("cm_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoCommunityWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &CommunityRmlModel::title, "title", Tx("Community", "Cộng đồng"));
    SyncField(b, &CommunityRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &CommunityRmlModel::eventsHead, "events_head", Tx("Community events", "Sự kiện cộng đồng"));
    SyncField(b, &CommunityRmlModel::noEventsLabel, "no_events_label", Tx("No events active.", "Chưa có sự kiện."));
    SyncField(b, &CommunityRmlModel::owedHead, "owed_head", Tx("Pending rewards", "Phần thưởng chờ nhận"));
    SyncField(b, &CommunityRmlModel::takeLabel, "take_label", Tx("Claim", "Nhận"));
    SyncField(b, &CommunityRmlModel::enterLabel, "enter_label", Tx("Submit", "Gửi"));
    SyncField(b, &CommunityRmlModel::giftLabel, "gift_label", Tx("Gift code", "Mã quà"));
    SyncField(b, &CommunityRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoCommunityWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();
    std::vector<CommunityEventItem> events;
    if (j.contains("events") && j["events"].is_array())
    {
        for (const auto& ev : j["events"])
        {
            events.push_back({JsonStr(ev, vi ? "titleVi" : "titleEn", JsonStr(ev, "titleEn")),
                              JsonStr(ev, vi ? "descriptionVi" : "descriptionEn", JsonStr(ev, "descriptionEn")),
                              "", JsonBool(ev, "done", false) ? Tx("Done", "Xong") : Tx("Open", "Mở"),
                              JsonBool(ev, "done", false)});
        }
    }
    SyncField(b, &CommunityRmlModel::loading, "loading", false);
    SyncField(b, &CommunityRmlModel::noEvents, "no_events", events.empty());
    SyncField(b, &CommunityRmlModel::events, "events", std::move(events));
    return true;
}

CHnmoGuildLevelsWindow& CHnmoGuildLevelsWindow::Instance()
{
    static CHnmoGuildLevelsWindow s_instance;
    return s_instance;
}

void CHnmoGuildLevelsWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoGuildsRequest();
}

void CHnmoGuildLevelsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoGuildLevelsWindow::BindModel(Rml::DataModelConstructor& c, GuildLevelsRmlModel& model)
{
    RegisterCommunityLine(c);
    auto ladStruct = c.RegisterStruct<GuildLadderItem>();
    ladStruct.RegisterMember("line", &GuildLadderItem::line);
    ladStruct.RegisterMember("mine", &GuildLadderItem::mine);
    c.RegisterArray<std::vector<GuildLadderItem>>();

    c.Bind("title", &model.title);
    c.Bind("loading", &model.loading);
    c.Bind("in_guild", &model.inGuild);
    c.Bind("has_ladder", &model.hasLadder);
    c.Bind("has_owed", &model.hasOwed);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("none_label", &model.noneLabel);
    c.Bind("guild_name", &model.guildName);
    c.Bind("level_text", &model.levelText);
    c.Bind("bar_width", &model.barWidth);
    c.Bind("xp_text", &model.xpText);
    c.Bind("rank_text", &model.rankText);
    c.Bind("mine_text", &model.mineText);
    c.Bind("buff_head", &model.buffHead);
    c.Bind("buff_text", &model.buffText);
    c.Bind("next_text", &model.nextText);
    c.Bind("ladder_head", &model.ladderHead);
    c.Bind("rewards_text", &model.rewardsText);
    c.Bind("owed_head", &model.owedHead);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("hint_text", &model.hintText);
    c.Bind("ladder", &model.ladder);
    c.Bind("owed", &model.owed);

    c.BindEventCallback("gl_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoGuildsAction(HnmoGuildsActionType::ClaimRewards, u"");
    });
    c.BindEventCallback("gl_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoGuildLevelsWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &GuildLevelsRmlModel::title, "title", Tx("Guild level", "Cấp bang hội"));
    SyncField(b, &GuildLevelsRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &GuildLevelsRmlModel::noneLabel, "none_label", Tx("Not in a guild.", "Chưa vào bang hội."));
    SyncField(b, &GuildLevelsRmlModel::buffHead, "buff_head", Tx("Guild buff", "Buff bang hội"));
    SyncField(b, &GuildLevelsRmlModel::ladderHead, "ladder_head", Tx("Guild ladder", "Bảng xếp hạng bang"));
    SyncField(b, &GuildLevelsRmlModel::owedHead, "owed_head", Tx("Pending rewards", "Phần thưởng chờ nhận"));
    SyncField(b, &GuildLevelsRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &GuildLevelsRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoGuildLevelsWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    std::vector<GuildLadderItem> ladder;
    if (j.contains("ladder") && j["ladder"].is_array())
    {
        for (const auto& l : j["ladder"])
            ladder.push_back({JsonStr(l, "name"), false});
    }
    SyncField(b, &GuildLevelsRmlModel::loading, "loading", false);
    SyncField(b, &GuildLevelsRmlModel::inGuild, "in_guild", JsonBool(j, "inGuild", false));
    const int level = JsonInt(j, "level");
    const int xp = JsonInt(j, "xp");
    const int levelXp = JsonInt(j, "levelXp");
    const int nextXp = JsonInt(j, "nextXp");
    const int rank = JsonInt(j, "rank");
    // The top level has no next one: its gauge is full.
    const bool hasNext = nextXp > levelXp;
    const int percent =
        hasNext ? static_cast<int>(100LL * std::clamp(xp - levelXp, 0, nextXp - levelXp) / (nextXp - levelXp)) : 100;
    const Rml::String xpHead = Tx("Guild XP: ", "XP bang: ") + std::to_string(xp);
    SyncField(b, &GuildLevelsRmlModel::guildName, "guild_name", JsonStr(j, "guildName"));
    SyncField(b, &GuildLevelsRmlModel::levelText, "level_text", Tx("Level ", "Cấp ") + std::to_string(level));
    SyncField(b, &GuildLevelsRmlModel::barWidth, "bar_width", std::to_string(percent) + "%");
    SyncField(b, &GuildLevelsRmlModel::xpText, "xp_text",
              hasNext ? xpHead + " / " + std::to_string(nextXp) : xpHead + Tx(" (top level)", " (cấp cao nhất)"));
    SyncField(b, &GuildLevelsRmlModel::rankText, "rank_text",
              rank > 0 ? Tx("This week: rank ", "Tuần này: hạng ") + std::to_string(rank)
                       : Tx("This week: no points yet.", "Tuần này: chưa có điểm."));
    SyncField(b, &GuildLevelsRmlModel::mineText, "mine_text",
              Tx("Your part this week: ", "Phần của bạn tuần này: ") + std::to_string(JsonInt(j, "myWeekXp")));
    SyncField(b, &GuildLevelsRmlModel::hasLadder, "has_ladder", !ladder.empty());
    SyncField(b, &GuildLevelsRmlModel::ladder, "ladder", std::move(ladder));
    return true;
}

CHnmoMarriageWindow& CHnmoMarriageWindow::Instance()
{
    static CHnmoMarriageWindow s_instance;
    return s_instance;
}

void CHnmoMarriageWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoMarriageCommand(HnmoMarriageActionType::Request, u"");
}

void CHnmoMarriageWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoMarriageWindow::BindModel(Rml::DataModelConstructor& c, MarriageRmlModel& model)
{
    c.Bind("loading", &model.loading);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("partner_input", &model.partnerInput);
    c.Bind("propose_label", &model.proposeLabel);
    c.Bind("accept_label", &model.acceptLabel);
    c.Bind("divorce_label", &model.divorceLabel);
    c.Bind("close_label", &model.closeLabel);

    c.BindEventCallback("mr_propose", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
        {
            const std::u16string partner = Utf8ToU16(m_View.Binder().GetModel().partnerInput);
            SocketClient->ToGameServer()->SendHnmoMarriageCommand(HnmoMarriageActionType::Propose, partner.c_str());
        }
    });
    c.BindEventCallback("mr_accept", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMarriageCommand(HnmoMarriageActionType::Accept, u"");
    });
    c.BindEventCallback("mr_divorce", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMarriageCommand(HnmoMarriageActionType::Divorce, u"");
    });
    c.BindEventCallback("mr_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMarriageWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &MarriageRmlModel::title, "title", Tx("Marriage", "Kết hôn"));
    SyncField(b, &MarriageRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &MarriageRmlModel::proposeLabel, "propose_label", Tx("Propose", "Cầu hôn"));
    SyncField(b, &MarriageRmlModel::acceptLabel, "accept_label", Tx("Accept", "Đồng ý"));
    SyncField(b, &MarriageRmlModel::divorceLabel, "divorce_label", Tx("Divorce", "Ly hôn"));
    SyncField(b, &MarriageRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoMarriageWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    SyncField(b, &MarriageRmlModel::loading, "loading", false);
    SyncField(b, &MarriageRmlModel::statusText, "status_text", JsonStr(j, "spouse", Tx("Single", "Độc thân")));
    return true;
}

CHnmoPartyOptionsWindow& CHnmoPartyOptionsWindow::Instance()
{
    static CHnmoPartyOptionsWindow s_instance;
    return s_instance;
}

void CHnmoPartyOptionsWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoPartyOptionsCommand(0, u"");
}

void CHnmoPartyOptionsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoPartyOptionsWindow::BindModel(Rml::DataModelConstructor& c, PartyOptionsRmlModel& model)
{
    c.Bind("loading", &model.loading);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("auto_accept_label", &model.autoAcceptLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);

    c.BindEventCallback("po_toggle_auto", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoPartyOptionsCommand(1, u"");
    });
    c.BindEventCallback("po_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoPartyOptionsCommand(0, u"");
    });
    c.BindEventCallback("po_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoPartyOptionsWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &PartyOptionsRmlModel::title, "title", Tx("Party Options", "Tùy chọn tổ đội"));
    SyncField(b, &PartyOptionsRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &PartyOptionsRmlModel::autoAcceptLabel, "auto_accept_label", Tx("Toggle Auto-Accept", "Bật/Tắt tự động nhận"));
    SyncField(b, &PartyOptionsRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &PartyOptionsRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoPartyOptionsWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    SyncField(b, &PartyOptionsRmlModel::loading, "loading", false);
    SyncField(b, &PartyOptionsRmlModel::statusText, "status_text",
              JsonBool(j, "autoAccept", false) ? Tx("Auto-accept: ON", "Tự động nhận: BẬT")
                                               : Tx("Auto-accept: OFF", "Tự động nhận: TẮT"));
    return true;
}

CHnmoArenaWindow& CHnmoArenaWindow::Instance()
{
    static CHnmoArenaWindow s_instance;
    return s_instance;
}

void CHnmoArenaWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoArenaTravelRequest(0, 0);
}

void CHnmoArenaWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoArenaWindow::BindModel(Rml::DataModelConstructor& c, ArenaRmlModel& model)
{
    auto qStruct = c.RegisterStruct<ArenaQueueItem>();
    qStruct.RegisterMember("mode", &ArenaQueueItem::mode);
    qStruct.RegisterMember("name", &ArenaQueueItem::name);
    qStruct.RegisterMember("waiting", &ArenaQueueItem::waiting);
    c.RegisterArray<std::vector<ArenaQueueItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("join_label", &model.joinLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("queues", &model.queues);

    c.BindEventCallback("ar_join", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (SocketClient != nullptr && !args.empty())
        {
            const std::uint8_t mode = static_cast<std::uint8_t>(std::strtoul(args[0].Get<Rml::String>().c_str(), nullptr, 10));
            SocketClient->ToGameServer()->SendHnmoArenaTravelRequest(1, mode);
        }
    });
    c.BindEventCallback("ar_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoArenaWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &ArenaRmlModel::title, "title", Tx("Arena", "Đấu trường"));
    SyncField(b, &ArenaRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &ArenaRmlModel::joinLabel, "join_label", Tx("Join", "Tham gia"));
    SyncField(b, &ArenaRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoArenaWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    std::vector<ArenaQueueItem> queues;
    if (j.contains("queues") && j["queues"].is_array())
    {
        for (const auto& q : j["queues"])
            queues.push_back({std::to_string(JsonInt(q, "mode")), JsonStr(q, "name"), std::to_string(JsonInt(q, "waiting"))});
    }
    SyncField(b, &ArenaRmlModel::loading, "loading", false);
    SyncField(b, &ArenaRmlModel::queues, "queues", std::move(queues));
    return true;
}
} // namespace mu::ui::hnmo
