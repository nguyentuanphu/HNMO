#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup5Windows.h"

#include "Engine/Object/ZzzCharacter.h"
#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"
#include "UI/Hnmo/HnmoMoneyAnswer.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <cctype>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <utility>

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

const nlohmann::json& Part(const nlohmann::json& of, const char* key)
{
    static const nlohmann::json none = nlohmann::json::object();
    return of.is_object() && of.contains(key) && of[key].is_object() ? of[key] : none;
}

// 2 for 2.0, 2.5 for 2.5: the bonuses of a guild level are decimal numbers.
std::string Decimal(const nlohmann::json& of, const char* key)
{
    if (!of.is_object() || !of.contains(key) || !of[key].is_number())
        return "0";
    char text[32];
    std::snprintf(text, sizeof(text), "%g", of[key].get<double>());
    return text;
}

std::string GuildBonus(const nlohmann::json& bonus)
{
    std::string text;
    const auto add = [&text](const std::string& part) { text += (text.empty() ? "" : ", ") + part; };
    if (const std::string exp = Decimal(bonus, "exp"); exp != "0")
        add("+" + exp + Tx("% EXP", "% KN"));
    if (const std::string zen = Decimal(bonus, "zen"); zen != "0")
        add("+" + zen + Tx("% zen from monsters", "% zen từ quái vật"));
    if (const std::string defense = Decimal(bonus, "defense"); defense != "0")
        add("+" + defense + Tx(" defense", " phòng thủ"));
    return text;
}

// The server's answer to a button of the guild level window; empty for any other state it sends.
std::string GuildAnswer(const nlohmann::json& state)
{
    const auto& event = Part(state, "event");
    const std::string type = JsonStr(event, "type");
    const std::string result = JsonStr(event, "result");
    if (result == "BagFull" && (type == "claim" || type == "goods"))
        return Tx("Your bag is full: the guild ladder rewards wait. Make room, then take them here.",
                  "Túi của bạn đã đầy: phần thưởng bảng xếp hạng bang hội đang chờ. Hãy dọn chỗ rồi nhận tại đây.");
    if (type == "claim")
        return result == "Ok" ? Tx("Guild ladder rewards received.", "Đã nhận phần thưởng bảng xếp hạng bang hội.")
                              : Tx("No guild ladder rewards are waiting.",
                                   "Không có phần thưởng bảng xếp hạng bang hội nào đang chờ.");
    return {};
}

// The server's answer to a button of the community window; empty for any other state it sends.
std::string CommunityAnswer(const nlohmann::json& state)
{
    const auto& event = Part(state, "event");
    const std::string type = JsonStr(event, "type");
    const std::string result = JsonStr(event, "result");
    const auto coins = [&event](const nlohmann::json& of) {
        return Grouped(JsonInt(event, "coins", JsonInt(of, "coins"))) + " " + CoinName(JsonStr(of, "coinType"));
    };
    if (type == "discord")
    {
        if (result == "Ok")
            return Fill(Tx("Thanks for joining our Discord: %s received.", "Cảm ơn bạn đã tham gia Discord: đã nhận %s."),
                        {coins(Part(state, "discord"))});
        if (result == "NotLinked")
            return Tx("Your account isn't linked to Discord yet: get a link code and type /link CODE in our Discord server.",
                      "Tài khoản của bạn chưa liên kết Discord: hãy lấy mã liên kết và gõ /link MÃ trong server Discord của chúng tôi.");
        if (result == "DiscordUserUsed")
            return Tx("This Discord user already got the coins for another account.",
                      "Người dùng Discord này đã nhận xu cho một tài khoản khác.");
        if (result == "AlreadyPaid")
            return Tx("You already got the Discord coins.", "Bạn đã nhận xu Discord rồi.");
    }
    if (type == "zalo")
    {
        if (result == "Ok" || result == "Pending")
            return Fill(Tx("Post the code %s in our Zalo group (or send it to the admin). The coins come when the admin approves it.",
                           "Hãy đăng mã %s trong nhóm Zalo của chúng tôi (hoặc gửi cho quản trị viên). Xu sẽ đến khi quản trị viên duyệt."),
                        {JsonStr(Part(state, "zalo"), "code")});
        if (result == "Paid")
            return Fill(Tx("Your Zalo claim was approved: %s received.", "Yêu cầu Zalo của bạn đã được duyệt: đã nhận %s."),
                        {coins(Part(state, "zalo"))});
        if (result == "AlreadyPaid")
            return Tx("You already got the Zalo coins.", "Bạn đã nhận xu Zalo rồi.");
    }
    if (type == "code")
    {
        if (result == "Ok")
        {
            for (const auto& named : JsonList(state, "events"))
            {
                if (JsonStr(named, "id") == JsonStr(event, "eventId"))
                    return Fill(Tx("Code accepted: %s. Reward: %s.", "Mã hợp lệ: %s. Phần thưởng: %s."),
                                {JsonBoth(named, "title"), RewardText(Part(named, "reward"), true)});
            }
            return Tx("Code entered.", "Đã nhập mã.");
        }
        if (result == "AlreadyEntered")
            return Tx("Your account already entered this code.", "Tài khoản của bạn đã nhập mã này rồi.");
        if (result == "NotStarted")
            return Tx("This event hasn't started yet.", "Sự kiện này chưa bắt đầu.");
        if (result == "Ended")
            return Tx("This event is over.", "Sự kiện này đã kết thúc.");
        return Tx("Unknown code.", "Mã không đúng.");
    }
    if (type == "claim" || type == "goods")
    {
        if (result == "Ok")
            return Tx("Community event rewards received.", "Đã nhận phần thưởng sự kiện cộng đồng.");
        if (result == "BagFull")
            return Tx("Your bag is full: the community event rewards wait. Make room, then take them here.",
                      "Túi đã đầy: phần thưởng sự kiện cộng đồng đang chờ. Hãy dọn chỗ rồi nhận tại đây.");
        if (type == "claim")
            return Tx("No community event rewards are waiting.", "Không có phần thưởng sự kiện cộng đồng nào đang chờ.");
    }
    return {};
}

void SendParty(BYTE action, const nlohmann::json& payload)
{
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoPartyOptionsCommand(action, Utf8ToU16(payload.dump()).c_str());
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

void CHnmoCommunityWindow::ResetSession()
{
    if (m_Open)
        Close();
    m_DiscordClaimSent = false;
    m_LinkCode.clear();
    m_Note.clear();
    m_State = nlohmann::json::object();
    auto& b = m_View.Binder();
    SyncField(b, &CommunityRmlModel::loading, "loading", true);
    SyncField(b, &CommunityRmlModel::discordOn, "discord_on", false);
    SyncField(b, &CommunityRmlModel::canLink, "can_link", false);
    SyncField(b, &CommunityRmlModel::canClaimDiscord, "can_claim_discord", false);
    SyncField(b, &CommunityRmlModel::discordDone, "discord_done", false);
    SyncField(b, &CommunityRmlModel::off, "off", false);
    SyncField(b, &CommunityRmlModel::canZalo, "can_zalo", false);
    SyncField(b, &CommunityRmlModel::zaloDone, "zalo_done", false);
    SyncField(b, &CommunityRmlModel::zaloOn, "zalo_on", false);
    SyncField(b, &CommunityRmlModel::noEvents, "no_events", true);
    SyncField(b, &CommunityRmlModel::hasCodeEvents, "has_code_events", false);
    SyncField(b, &CommunityRmlModel::hasOwed, "has_owed", false);
    SyncField(b, &CommunityRmlModel::discordText, "discord_text", Rml::String());
    SyncField(b, &CommunityRmlModel::zaloText, "zalo_text", Rml::String());
    SyncField(b, &CommunityRmlModel::discordCode, "discord_code", Rml::String());
    SyncField(b, &CommunityRmlModel::zaloCode, "zalo_code", Rml::String());
    SyncField(b, &CommunityRmlModel::zaloInput, "zalo_input", Rml::String());
    SyncField(b, &CommunityRmlModel::codeInput, "code_input", Rml::String());
    SyncField(b, &CommunityRmlModel::hintText, "hint_text", Rml::String());
    SyncField(b, &CommunityRmlModel::events, "events", std::vector<CommunityEventItem>{});
    SyncField(b, &CommunityRmlModel::owed, "owed", std::vector<CommunityLineItem>{});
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
    c.BindEventCallback("cm_link", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendDiscordLinkCodeRequest();
    });
    c.BindEventCallback("cm_discord", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoCommunityAction(HnmoCommunityActionType::ClaimDiscord, u"");
    });
    c.BindEventCallback("cm_zalo", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        const std::u16string name = Utf8ToU16(m_View.Binder().GetModel().zaloInput);
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoCommunityAction(HnmoCommunityActionType::ClaimZalo, name.c_str());
    });
    c.BindEventCallback("cm_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoCommunityAction(HnmoCommunityActionType::ClaimRewards, u"");
    });
    c.BindEventCallback("cm_code", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        const std::u16string code = Utf8ToU16(m_View.Binder().GetModel().codeInput);
        if (SocketClient != nullptr && !code.empty())
        {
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
    SyncField(b, &CommunityRmlModel::noEventsLabel, "no_events_label", Tx("No community events right now.", "Hiện không có sự kiện cộng đồng nào."));
    SyncField(b, &CommunityRmlModel::owedHead, "owed_head",
              Tx("Rewards waiting for room in your bag", "Phần thưởng đang chờ chỗ trống trong túi"));
    SyncField(b, &CommunityRmlModel::takeLabel, "take_label", Tx("Take", "Nhận"));
    SyncField(b, &CommunityRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &CommunityRmlModel::linkLabel, "link_label", Tx("Link code", "Mã liên kết"));
    SyncField(b, &CommunityRmlModel::discordHead, "discord_head", Rml::String("Discord"));
    SyncField(b, &CommunityRmlModel::zaloHead, "zalo_head", Rml::String("Zalo"));
    SyncField(b, &CommunityRmlModel::zaloPlaceholder, "zalo_placeholder",
              Tx("Your name in Zalo", "Tên của bạn trên Zalo"));
    SyncField(b, &CommunityRmlModel::codePlaceholder, "code_placeholder", Tx("Event code", "Mã sự kiện"));
    SyncField(b, &CommunityRmlModel::offLabel, "off_label",
              Tx("There are no community rewards on this server right now.",
                 "Hiện server này chưa có phần thưởng cộng đồng."));
    SyncField(b, &CommunityRmlModel::enterLabel, "enter_label", Tx("Enter", "Nhập"));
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
    m_State = std::move(j);
    m_Note = CommunityAnswer(m_State);
    const auto& discord = Part(m_State, "discord");
    // As on the web: a linked account takes its coins by itself, once.
    if (JsonBool(discord, "on") && JsonBool(discord, "linked") && !JsonBool(discord, "paid") && !m_DiscordClaimSent)
    {
        m_DiscordClaimSent = true;
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoCommunityAction(HnmoCommunityActionType::ClaimDiscord, u"");
    }
    SyncField(m_View.Binder(), &CommunityRmlModel::loading, "loading", false);
    Fill();
    return true;
}

bool CHnmoCommunityWindow::HandleLinkCode(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size < 16 || data[0] != 0xC1 || data[2] != 0xF5 || data[3] != 0x05)
        return false;
    const char* text = reinterpret_cast<const char*>(data + 5);
    const std::string code(text, std::find(text, text + 10, '\0'));
    if (data[4] == 0 && !code.empty())
    {
        m_LinkCode = code;
        m_Note = hnmo::Fill(Tx("In our Discord server, type /link %s (valid for %s minutes).",
                               "Trong server Discord của chúng tôi, gõ /link %s (có hiệu lực %s phút)."),
                            {code, std::to_string(data[15])});
    }
    else if (data[4] == 2)
        m_Note = Tx("A link code was made a moment ago. Wait a little before asking again.",
                    "Mã liên kết vừa được tạo. Hãy đợi một lát rồi yêu cầu lại.");
    else
        m_Note = Tx("Linking to Discord isn't available on this server.", "Server này chưa hỗ trợ liên kết Discord.");
    m_View.Ensure();
    Fill();
    return true;
}

void CHnmoCommunityWindow::Fill()
{
    auto& b = m_View.Binder();
    // Coins are for a season with a cash shop (not Classic).
    const bool coinsShown = ShowsCoins();
    const auto& discord = Part(m_State, "discord");
    const bool discordOn = JsonBool(discord, "on");
    const bool paid = JsonBool(discord, "paid");
    const bool linked = JsonBool(discord, "linked");
    const bool canLink = JsonBool(discord, "linkAvailable");
    const std::string discordCoins = Grouped(JsonInt(discord, "coins")) + " " + CoinName(JsonStr(discord, "coinType"));
    SyncField(b, &CommunityRmlModel::discordOn, "discord_on", discordOn && coinsShown);
    SyncField(b, &CommunityRmlModel::discordDone, "discord_done", paid);
    SyncField(b, &CommunityRmlModel::discordCode, "discord_code", Rml::String(!paid && !linked ? m_LinkCode : ""));
    SyncField(b, &CommunityRmlModel::canLink, "can_link", discordOn && !paid && !linked && canLink);
    SyncField(b, &CommunityRmlModel::canClaimDiscord, "can_claim_discord", discordOn && !paid && linked);
    SyncField(b, &CommunityRmlModel::discordText, "discord_text",
              Rml::String(hnmo::Fill(
                  paid     ? Tx("Discord linked: you got %s.", "Đã liên kết Discord: bạn đã nhận %s.")
                  : linked ? Tx("Discord linked: take %s.", "Đã liên kết Discord: hãy nhận %s.")
                  : canLink
                      ? Tx("Join our Discord and link your account: %s once. Get a link code, then type /link CODE in the Discord server.",
                           "Tham gia Discord và liên kết tài khoản: nhận %s một lần. Lấy mã liên kết rồi gõ /link MÃ trong server Discord.")
                      : Tx("Join our Discord and link your account: %s once (the Discord bot isn't set up yet).",
                           "Tham gia Discord và liên kết tài khoản: nhận %s một lần (bot Discord chưa được cài đặt)."),
                  {discordCoins})));

    const auto& zalo = Part(m_State, "zalo");
    const bool zaloOn = JsonBool(zalo, "on");
    const std::string status = JsonStr(zalo, "status");
    const std::string zaloCoins = Grouped(JsonInt(zalo, "coins")) + " " + CoinName(JsonStr(zalo, "coinType"));
    SyncField(b, &CommunityRmlModel::zaloOn, "zalo_on", zaloOn && coinsShown);
    SyncField(b, &CommunityRmlModel::zaloDone, "zalo_done", status == "Approved");
    SyncField(b, &CommunityRmlModel::zaloCode, "zalo_code", Rml::String(status == "Pending" ? JsonStr(zalo, "code") : ""));
    SyncField(b, &CommunityRmlModel::canZalo, "can_zalo", zaloOn && (status == "None" || status == "Rejected"));
    SyncField(b, &CommunityRmlModel::zaloText, "zalo_text",
              Rml::String(hnmo::Fill(
                  status == "Approved" ? Tx("Zalo group joined: you got %s.", "Đã tham gia nhóm Zalo: bạn đã nhận %s.")
                  : status == "Pending"
                      ? Tx("Post this code in our Zalo group (or send it to the admin); the admin approves it, then %s come.",
                           "Hãy đăng mã này trong nhóm Zalo (hoặc gửi cho quản trị viên); khi quản trị viên duyệt, bạn sẽ nhận %s.")
                  : status == "Rejected"
                      ? Tx("Your Zalo claim wasn't approved. Join the group, then claim again: %s once.",
                           "Yêu cầu Zalo của bạn chưa được duyệt. Hãy tham gia nhóm rồi yêu cầu lại: nhận %s một lần.")
                      : Tx("Join our Zalo group, then claim %s once: you get a code to post in the group.",
                           "Tham gia nhóm Zalo rồi yêu cầu nhận %s một lần: bạn sẽ có mã để đăng trong nhóm."),
                  {zaloCoins})));

    std::vector<CommunityEventItem> events;
    bool codeEvents = false;
    for (const auto& ev : JsonList(m_State, "events"))
    {
        const std::string phase = JsonStr(ev, "phase");
        const bool entered = JsonBool(ev, "entered");
        const bool winner = JsonBool(ev, "winner");
        const bool hasCode = JsonBool(ev, "hasCode");
        const std::string start = LocalTimeOf(JsonLong(ev, "start"));
        const std::string end = LocalTimeOf(JsonLong(ev, "end"));
        std::string when = !start.empty() && !end.empty() ? start + " - " + end
                           : !end.empty()                 ? hnmo::Fill(Tx("Until %s", "Đến %s"), {end})
                           : !start.empty()               ? hnmo::Fill(Tx("From %s", "Từ %s"), {start})
                                                          : std::string{};
        if (const std::string reward = RewardText(Part(ev, "reward"), true); !reward.empty())
            when += (when.empty() ? "" : ". ") + hnmo::Fill(Tx("Reward: %s", "Phần thưởng: %s"), {reward});
        CommunityEventItem item;
        item.title = JsonBoth(ev, "title");
        item.description = JsonBoth(ev, "description");
        item.when = when;
        item.status = winner                ? Tx("You are a winner!", "Bạn là người thắng!")
                      : entered             ? Tx("Code entered.", "Đã nhập mã.")
                      : phase == "Upcoming" ? Tx("Starts later.", "Sắp diễn ra.")
                      : phase == "Ended"    ? Tx("Over.", "Đã kết thúc.")
                      : hasCode             ? Tx("Enter the event code below.", "Nhập mã sự kiện bên dưới.")
                                            : Tx("Winners are chosen by the admin.", "Người thắng do quản trị viên chọn.");
        item.done = entered || winner;
        codeEvents = codeEvents || (hasCode && phase == "Open" && !entered);
        events.push_back(std::move(item));
    }
    std::vector<CommunityLineItem> owed;
    for (const auto& o : JsonList(m_State, "owed"))
        owed.push_back({JsonBoth(o, "title") + ": " + RewardText(Part(o, "reward"), true)});

    SyncField(b, &CommunityRmlModel::off, "off", !discordOn && !zaloOn && events.empty());
    SyncField(b, &CommunityRmlModel::hintText, "hint_text", Rml::String(m_Note));
    SyncField(b, &CommunityRmlModel::hasCodeEvents, "has_code_events", codeEvents);
    SyncField(b, &CommunityRmlModel::noEvents, "no_events", events.empty());
    SyncField(b, &CommunityRmlModel::events, "events", std::move(events));
    SyncField(b, &CommunityRmlModel::hasOwed, "has_owed", !owed.empty());
    SyncField(b, &CommunityRmlModel::owed, "owed", std::move(owed));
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
    SyncField(b, &GuildLevelsRmlModel::noneLabel, "none_label", 
              Tx("Join a guild: the members' play raises its level, and its level gives the online members a small buff.",
                 "Hãy vào một bang hội: việc chơi của các thành viên nâng cấp bang, và cấp bang cho thành viên đang chơi một hiệu ứng nhỏ."));
    SyncField(b, &GuildLevelsRmlModel::buffHead, "buff_head", Tx("Guild buff", "Hiệu ứng bang hội"));
    SyncField(b, &GuildLevelsRmlModel::ladderHead, "ladder_head", 
              Tx("Guild ladder this week", "Bảng xếp hạng bang hội tuần này"));
    SyncField(b, &GuildLevelsRmlModel::owedHead, "owed_head",
              Tx("Rewards waiting for room in your bag", "Phần thưởng đang chờ chỗ trống trong túi"));
    SyncField(b, &GuildLevelsRmlModel::claimLabel, "claim_label", Tx("Take", "Nhận"));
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
    const bool inGuild = JsonBool(j, "inGuild");
    const std::string guild = JsonStr(j, "guildName");
    const bool coinsShown = ShowsCoins();
    std::vector<GuildLadderItem> ladder;
    for (const auto& l : JsonList(j, "ladder"))
    {
        const std::string name = JsonStr(l, "name");
        ladder.push_back({Fill(Tx("%s. %s, level %s: %s", "%s. %s, cấp %s: %s"),
                               {std::to_string(JsonInt(l, "rank")), name, std::to_string(JsonInt(l, "level")),
                                Grouped(JsonLong(l, "xp"))}),
                          inGuild && name == guild});
    }
    std::string rewards;
    for (const auto& r : JsonList(j, "rewards"))
    {
        const int from = JsonInt(r, "from");
        const int to = JsonInt(r, "to");
        const std::string reward = RewardText(r, coinsShown);
        if (reward.empty())
            continue;
        rewards += (rewards.empty() ? "#" : "; #") + std::to_string(from) + (to > from ? "-" + std::to_string(to) : "") +
                   " " + reward;
    }
    if (!rewards.empty())
        rewards = Tx("Monday rewards for every member: ", "Thưởng thứ Hai cho mỗi thành viên: ") + rewards;
    std::vector<CommunityLineItem> owed;
    for (const auto& o : JsonList(j, "owed"))
        owed.push_back({Fill(Tx("Rank %s: %s", "Hạng %s: %s"),
                             {std::to_string(JsonInt(o, "rank")), RewardText(Part(o, "reward"), true)})});

    const int level = JsonInt(j, "level");
    const std::int64_t xp = JsonLong(j, "xp");
    const std::int64_t levelXp = JsonLong(j, "levelXp");
    const std::int64_t nextXp = JsonLong(j, "nextXp");
    // The top level has no next one: its gauge is full.
    const bool hasNext = nextXp > levelXp;
    const std::int64_t percent =
        hasNext ? 100 * std::clamp<std::int64_t>(xp - levelXp, 0, nextXp - levelXp) / (nextXp - levelXp) : 100;
    const std::string weekLeft = TimeLeft(JsonLong(j, "weekEnds") - JsonLong(j, "now"));
    const int rank = JsonInt(j, "rank");
    const int cap = JsonInt(j, "dailyCap");
    const auto& buff = Part(j, "buff");
    const auto& nextBuff = Part(j, "nextBuff");
    std::string hint = GuildAnswer(j);
    if (hint.empty())
        hint = Tx("Guild XP comes from monsters, events, world bosses, missions, time in the game and the castle siege.",
                  "KN bang hội đến từ quái vật, sự kiện, boss thế giới, nhiệm vụ, thời gian trong trò chơi và công thành.");

    SyncField(b, &GuildLevelsRmlModel::loading, "loading", false);
    SyncField(b, &GuildLevelsRmlModel::inGuild, "in_guild", inGuild);
    SyncField(b, &GuildLevelsRmlModel::guildName, "guild_name", Rml::String(guild));
    SyncField(b, &GuildLevelsRmlModel::levelText, "level_text", Tx("Level ", "Cấp ") + std::to_string(level));
    SyncField(b, &GuildLevelsRmlModel::barWidth, "bar_width", Rml::String(std::to_string(percent) + "%"));
    SyncField(b, &GuildLevelsRmlModel::xpText, "xp_text",
              Rml::String(hasNext ? Fill(Tx("Guild XP: %s / %s (level %s)", "KN bang hội: %s / %s (cấp %s)"),
                                         {Grouped(xp), Grouped(nextXp), std::to_string(level + 1)})
                                  : Fill(Tx("Guild XP: %s (top level)", "KN bang hội: %s (cấp cao nhất)"), {Grouped(xp)})));
    SyncField(b, &GuildLevelsRmlModel::rankText, "rank_text",
              Rml::String(rank > 0 ? Fill(Tx("This week: %s points, rank %s. The week ends in %s.",
                                             "Tuần này: %s điểm, hạng %s. Tuần kết thúc sau %s."),
                                          {Grouped(JsonLong(j, "weekXp")), std::to_string(rank), weekLeft})
                                   : Fill(Tx("This week: no points yet. The week ends in %s.",
                                             "Tuần này: chưa có điểm. Tuần kết thúc sau %s."),
                                          {weekLeft})));
    const std::string mine = Grouped(JsonLong(j, "myWeekXp"));
    SyncField(b, &GuildLevelsRmlModel::mineText, "mine_text",
              Rml::String(cap > 0 ? Fill(Tx("Your part this week: %s, today %s / %s",
                                            "Phần của bạn tuần này: %s, hôm nay %s / %s"),
                                         {mine, Grouped(JsonLong(j, "today")), Grouped(cap)})
                                  : Fill(Tx("Your part this week: %s", "Phần của bạn tuần này: %s"), {mine})));
    SyncField(b, &GuildLevelsRmlModel::buffText, "buff_text",
              Rml::String(buff.empty() ? std::string(Tx("No buff at this level.", "Cấp này chưa có hiệu ứng."))
                                       : JsonBoth(j, "buffName") + ": " + GuildBonus(buff)));
    SyncField(b, &GuildLevelsRmlModel::nextText, "next_text",
              Rml::String(nextBuff.empty() ? std::string{}
                                           : Fill(Tx("Level %s: %s", "Cấp %s: %s"),
                                                  {std::to_string(JsonInt(nextBuff, "level")), GuildBonus(nextBuff)})));
    SyncField(b, &GuildLevelsRmlModel::rewardsText, "rewards_text", Rml::String(rewards));
    SyncField(b, &GuildLevelsRmlModel::hintText, "hint_text", Rml::String(hint));
    SyncField(b, &GuildLevelsRmlModel::hasLadder, "has_ladder", !ladder.empty());
    SyncField(b, &GuildLevelsRmlModel::ladder, "ladder", std::move(ladder));
    SyncField(b, &GuildLevelsRmlModel::hasOwed, "has_owed", !owed.empty());
    SyncField(b, &GuildLevelsRmlModel::owed, "owed", std::move(owed));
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

void CHnmoMarriageWindow::ResetSession()
{
    if (m_Open)
        Close();
    m_DivorceAsked = false;
    auto& b = m_View.Binder();
    SyncField(b, &MarriageRmlModel::loading, "loading", true);
    SyncField(b, &MarriageRmlModel::on, "on", false);
    SyncField(b, &MarriageRmlModel::married, "married", false);
    SyncField(b, &MarriageRmlModel::single, "single", false);
    SyncField(b, &MarriageRmlModel::hasProposal, "has_proposal", false);
    SyncField(b, &MarriageRmlModel::canTitle, "can_title", false);
    SyncField(b, &MarriageRmlModel::canWarp, "can_warp", false);
    SyncField(b, &MarriageRmlModel::hasCouples, "has_couples", false);
    SyncField(b, &MarriageRmlModel::answerText, "answer_text", Rml::String());
    SyncField(b, &MarriageRmlModel::rulesText, "rules_text", Rml::String());
    SyncField(b, &MarriageRmlModel::bonusRulesText, "bonus_rules_text", Rml::String());
    SyncField(b, &MarriageRmlModel::statusText, "status_text", Rml::String());
    SyncField(b, &MarriageRmlModel::bonusText, "bonus_text", Rml::String());
    SyncField(b, &MarriageRmlModel::proposalText, "proposal_text", Rml::String());
    SyncField(b, &MarriageRmlModel::waitingText, "waiting_text", Rml::String());
    SyncField(b, &MarriageRmlModel::partnerInput, "partner_input", Rml::String());
    SyncField(b, &MarriageRmlModel::titleInput, "title_input", Rml::String());
    SyncField(b, &MarriageRmlModel::couples, "couples", std::vector<CommunityLineItem>{});
}

void CHnmoMarriageWindow::BindModel(Rml::DataModelConstructor& c, MarriageRmlModel& model)
{
    RegisterCommunityLine(c);
    c.Bind("loading", &model.loading);
    c.Bind("on", &model.on);
    c.Bind("married", &model.married);
    c.Bind("single", &model.single);
    c.Bind("has_proposal", &model.hasProposal);
    c.Bind("can_title", &model.canTitle);
    c.Bind("can_warp", &model.canWarp);
    c.Bind("has_couples", &model.hasCouples);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("answer_text", &model.answerText);
    c.Bind("rules_text", &model.rulesText);
    c.Bind("bonus_rules_text", &model.bonusRulesText);
    c.Bind("status_text", &model.statusText);
    c.Bind("bonus_text", &model.bonusText);
    c.Bind("proposal_text", &model.proposalText);
    c.Bind("waiting_text", &model.waitingText);
    c.Bind("partner_input", &model.partnerInput);
    c.Bind("partner_placeholder", &model.partnerPlaceholder);
    c.Bind("title_input", &model.titleInput);
    c.Bind("title_placeholder", &model.titlePlaceholder);
    c.Bind("title_label", &model.titleLabel);
    c.Bind("propose_label", &model.proposeLabel);
    c.Bind("accept_label", &model.acceptLabel);
    c.Bind("decline_label", &model.declineLabel);
    c.Bind("warp_label", &model.warpLabel);
    c.Bind("divorce_label", &model.divorceLabel);
    c.Bind("couples_head", &model.couplesHead);
    c.Bind("couples", &model.couples);
    c.Bind("close_label", &model.closeLabel);

    const auto send = [](HnmoMarriageActionType action) {
        return [action](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
            if (SocketClient != nullptr)
                SocketClient->ToGameServer()->SendHnmoMarriageCommand(action, u"");
        };
    };
    c.BindEventCallback("mr_accept", send(HnmoMarriageActionType::Accept));
    c.BindEventCallback("mr_decline", send(HnmoMarriageActionType::Decline));
    c.BindEventCallback("mr_warp", send(HnmoMarriageActionType::TeleportToSpouse));
    c.BindEventCallback("mr_propose", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        const std::u16string partner = Utf8ToU16(m_View.Binder().GetModel().partnerInput);
        if (SocketClient != nullptr && !partner.empty())
            SocketClient->ToGameServer()->SendHnmoMarriageCommand(HnmoMarriageActionType::Propose, partner.c_str());
    });
    c.BindEventCallback("mr_title", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        const std::u16string title = Utf8ToU16(m_View.Binder().GetModel().titleInput);
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMarriageCommand(HnmoMarriageActionType::SetTitle, title.c_str());
    });
    c.BindEventCallback("mr_divorce", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (!m_DivorceAsked)
        {
            m_DivorceAsked = true;
            SyncField(m_View.Binder(), &MarriageRmlModel::divorceLabel, "divorce_label",
                      Tx("Really divorce?", "Ly hôn thật chứ?"));
            return;
        }
        m_DivorceAsked = false;
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMarriageCommand(HnmoMarriageActionType::Divorce, u"");
    });
    c.BindEventCallback("mr_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMarriageWindow::RefreshLabels()
{
    m_DivorceAsked = false;
    auto& b = m_View.Binder();
    SyncField(b, &MarriageRmlModel::title, "title", Tx("Marriage", "Kết hôn"));
    SyncField(b, &MarriageRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &MarriageRmlModel::partnerPlaceholder, "partner_placeholder",
              Tx("Partner character name", "Tên nhân vật bạn đời"));
    SyncField(b, &MarriageRmlModel::titlePlaceholder, "title_placeholder",
              Tx("Custom couple title", "Nhập danh hiệu phu thê"));
    SyncField(b, &MarriageRmlModel::titleLabel, "title_label", Tx("Set title", "Đặt danh hiệu"));
    SyncField(b, &MarriageRmlModel::proposeLabel, "propose_label", Tx("Propose", "Cầu hôn"));
    SyncField(b, &MarriageRmlModel::acceptLabel, "accept_label", Tx("Accept", "Đồng ý"));
    SyncField(b, &MarriageRmlModel::declineLabel, "decline_label", Tx("Decline", "Từ chối"));
    SyncField(b, &MarriageRmlModel::warpLabel, "warp_label", Tx("Warp to spouse", "Tới bên bạn đời"));
    SyncField(b, &MarriageRmlModel::divorceLabel, "divorce_label", Tx("Divorce", "Ly hôn"));
    SyncField(b, &MarriageRmlModel::couplesHead, "couples_head", Tx("Married couples", "Danh sách cặp đôi"));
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
    const bool on = JsonBool(j, "enabled");
    const auto& rules = Part(j, "rules");
    const auto& me = Part(j, "me");
    const bool married = on && JsonBool(me, "married");
    const std::string incoming = JsonStr(me, "incomingProposalFrom");
    const std::string outgoing = JsonStr(me, "outgoingProposalTo");

    std::string requirements = Fill(Tx("Requirements: level %s+. Ceremony fee: %s Zen.", "Điều kiện: cấp %s+. Phí lễ: %s Zen."),
                                    {std::to_string(JsonInt(rules, "minLevel")), Grouped(JsonLong(rules, "ceremonyZenCost"))});
    if (JsonBool(rules, "requireCeremonyLocation"))
        requirements += Fill(Tx(" Devias Church (%s, %s).", " Nhà thờ Devias (%s, %s)."),
                             {std::to_string(JsonInt(rules, "ceremonyX")), std::to_string(JsonInt(rules, "ceremonyY"))});
    std::vector<CommunityLineItem> couples;
    for (const auto& couple : JsonList(j, "couples"))
    {
        if (couples.size() == 10)
            break;
        const std::string title = JsonStr(couple, "title");
        couples.push_back({JsonStr(couple, "partnerA") + " + " + JsonStr(couple, "partnerB") +
                           (title.empty() ? "" : ", " + title) +
                           Fill(Tx(" (%s days)", " (%s ngày)"), {std::to_string(JsonInt(couple, "days"))})});
    }

    SyncField(b, &MarriageRmlModel::loading, "loading", false);
    SyncField(b, &MarriageRmlModel::on, "on", on);
    SyncField(b, &MarriageRmlModel::married, "married", married);
    SyncField(b, &MarriageRmlModel::single, "single", on && !me.empty() && !married);
    SyncField(b, &MarriageRmlModel::hasProposal, "has_proposal", on && !incoming.empty());
    SyncField(b, &MarriageRmlModel::canTitle, "can_title", married && JsonBool(rules, "allowCustomTitle"));
    SyncField(b, &MarriageRmlModel::canWarp, "can_warp", married && JsonBool(rules, "allowSpouseWarp"));
    SyncField(b, &MarriageRmlModel::answerText, "answer_text",
              Rml::String(on ? JsonBoth(Part(j, "event"), "text")
                             : std::string(Tx("Marriage is currently turned off on this server.",
                                              "Tính năng Kết hôn hiện đang tắt trên server."))));
    SyncField(b, &MarriageRmlModel::rulesText, "rules_text", Rml::String(requirements));
    SyncField(b, &MarriageRmlModel::bonusRulesText, "bonus_rules_text",
              Rml::String(Fill(Tx("Hunting together in a party: +%s% EXP and +%s defense. Divorce fee: %s Zen, then a wait of %s hours.",
                                  "Tổ đội cùng săn quái: +%s% EXP và +%s phòng thủ. Phí ly hôn: %s Zen, sau đó chờ %s giờ."),
                               {Decimal(rules, "partyExpBonusPercent"), Decimal(rules, "partyDefenseBonus"),
                                Grouped(JsonLong(rules, "divorceZenFee")), Decimal(rules, "remarryCooldownHours")})));
    SyncField(b, &MarriageRmlModel::statusText, "status_text",
              Rml::String(married ? Fill(Tx("Married to %s. Couple title: %s", "Bạn đời: %s. Danh hiệu: %s"),
                                         {JsonStr(me, "spouse"), JsonBoth(me, "title")})
                                  : std::string(Tx("You aren't married.", "Bạn chưa kết hôn."))));
    SyncField(b, &MarriageRmlModel::bonusText, "bonus_text",
              JsonBool(me, "bonusActiveNow") ? Tx("The couple's bonus is active.", "Hiệu ứng phu thê đang kích hoạt.")
                                             : Tx("Join the same party and map as your spouse to activate the bonus.",
                                                  "Hãy vào cùng tổ đội và bản đồ với bạn đời để kích hoạt hiệu ứng."));
    SyncField(b, &MarriageRmlModel::proposalText, "proposal_text",
              Rml::String(Fill(Tx("Proposal from %s!", "%s đã gửi lời cầu hôn tới bạn!"), {incoming})));
    SyncField(b, &MarriageRmlModel::waitingText, "waiting_text",
              Rml::String(outgoing.empty() ? std::string{}
                                           : Fill(Tx("Waiting for %s to accept...", "Đang chờ %s đồng ý..."), {outgoing})));
    // What the player is typing stays: the server also sends states which nobody asked for.
    if (b.GetModel().titleInput.empty())
        SyncField(b, &MarriageRmlModel::titleInput, "title_input", Rml::String(JsonStr(me, "customTitle")));
    SyncField(b, &MarriageRmlModel::hasCouples, "has_couples", !couples.empty());
    SyncField(b, &MarriageRmlModel::couples, "couples", std::move(couples));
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
        SocketClient->ToGameServer()->SendHnmoPartyOptionsCommand(0, u"{}");
}

void CHnmoPartyOptionsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoPartyOptionsWindow::ResetSession()
{
    if (m_Open)
        Close();
    auto& b = m_View.Binder();
    SyncField(b, &PartyOptionsRmlModel::loading, "loading", true);
    SyncField(b, &PartyOptionsRmlModel::on, "on", false);
    SyncField(b, &PartyOptionsRmlModel::canPassword, "can_password", false);
    SyncField(b, &PartyOptionsRmlModel::isLeader, "is_leader", false);
    SyncField(b, &PartyOptionsRmlModel::hasOwnAd, "has_own_ad", false);
    SyncField(b, &PartyOptionsRmlModel::noAds, "no_ads", true);
    SyncField(b, &PartyOptionsRmlModel::answerText, "answer_text", Rml::String());
    SyncField(b, &PartyOptionsRmlModel::passwordInput, "password_input", Rml::String());
    SyncField(b, &PartyOptionsRmlModel::spotInput, "spot_input", Rml::String());
    SyncField(b, &PartyOptionsRmlModel::adPasswordInput, "ad_password_input", Rml::String());
    SyncField(b, &PartyOptionsRmlModel::ads, "ads", std::vector<PartyAdItem>{});
}

void CHnmoPartyOptionsWindow::BindModel(Rml::DataModelConstructor& c, PartyOptionsRmlModel& model)
{
    auto ad = c.RegisterStruct<PartyAdItem>();
    ad.RegisterMember("leader", &PartyAdItem::leader);
    ad.RegisterMember("spot", &PartyAdItem::spot);
    ad.RegisterMember("detail", &PartyAdItem::detail);
    ad.RegisterMember("can_join", &PartyAdItem::canJoin);
    c.RegisterArray<std::vector<PartyAdItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("on", &model.on);
    c.Bind("can_password", &model.canPassword);
    c.Bind("is_leader", &model.isLeader);
    c.Bind("has_own_ad", &model.hasOwnAd);
    c.Bind("no_ads", &model.noAds);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("answer_text", &model.answerText);
    c.Bind("password_input", &model.passwordInput);
    c.Bind("password_placeholder", &model.passwordPlaceholder);
    c.Bind("password_label", &model.passwordLabel);
    c.Bind("spot_input", &model.spotInput);
    c.Bind("spot_placeholder", &model.spotPlaceholder);
    c.Bind("ad_password_input", &model.adPasswordInput);
    c.Bind("ad_password_placeholder", &model.adPasswordPlaceholder);
    c.Bind("advertise_label", &model.advertiseLabel);
    c.Bind("stop_label", &model.stopLabel);
    c.Bind("ads_head", &model.adsHead);
    c.Bind("no_ads_label", &model.noAdsLabel);
    c.Bind("join_label", &model.joinLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("ads", &model.ads);

    c.BindEventCallback("po_password", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        SendParty(2, {{"password", std::string(m_View.Binder().GetModel().passwordInput)}});
    });
    c.BindEventCallback("po_advertise", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        const auto& m = m_View.Binder().GetModel();
        SendParty(1, {{"spot", std::string(m.spotInput)},
                      {"password", std::string(m.adPasswordInput)},
                      {"minLevel", 1},
                      {"maxLevel", 0}});
    });
    c.BindEventCallback("po_stop", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        SendParty(4, nlohmann::json::object());
    });
    c.BindEventCallback("po_join", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            SendParty(3, {{"leader", std::string(args[0].Get<Rml::String>())}});
    });
    c.BindEventCallback("po_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        SendParty(0, nlohmann::json::object());
    });
    c.BindEventCallback("po_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoPartyOptionsWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &PartyOptionsRmlModel::title, "title", Tx("Quick party", "Tổ đội nhanh"));
    SyncField(b, &PartyOptionsRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &PartyOptionsRmlModel::passwordPlaceholder, "password_placeholder",
              Tx("Party password", "Mật khẩu nhóm"));
    SyncField(b, &PartyOptionsRmlModel::passwordLabel, "password_label", Tx("Join", "Vào nhóm"));
    SyncField(b, &PartyOptionsRmlModel::spotPlaceholder, "spot_placeholder", Tx("Hunting spot", "Bãi săn"));
    SyncField(b, &PartyOptionsRmlModel::adPasswordPlaceholder, "ad_password_placeholder",
              Tx("Password (optional)", "Mật khẩu (nếu muốn)"));
    SyncField(b, &PartyOptionsRmlModel::advertiseLabel, "advertise_label", Tx("Advertise", "Đăng tin"));
    SyncField(b, &PartyOptionsRmlModel::stopLabel, "stop_label", Tx("Stop", "Tắt tin"));
    SyncField(b, &PartyOptionsRmlModel::adsHead, "ads_head",
              Tx("Open hunting spot parties", "Nhóm đang tìm người tại bãi săn"));
    SyncField(b, &PartyOptionsRmlModel::noAdsLabel, "no_ads_label",
              Tx("No open spot parties listed right now.", "Hiện chưa có nhóm nào đăng tìm người."));
    SyncField(b, &PartyOptionsRmlModel::joinLabel, "join_label", Tx("Join", "Vào nhóm"));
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
    const bool on = JsonBool(j, "enabled");
    std::vector<PartyAdItem> ads;
    for (const auto& a : JsonList(j, "ads"))
    {
        PartyAdItem item;
        item.leader = JsonStr(a, "leaderName");
        item.spot = Fill("%s (%s/%s)", {JsonStr(a, "spotName"), std::to_string(JsonInt(a, "memberCount")),
                                          std::to_string(JsonInt(a, "maxSize"))});
        item.detail = item.leader + ", " + JsonStr(a, "mapName") +
                      (JsonBool(a, "hasPassword") ? Tx(", password", ", có mật khẩu") : Tx(", free to join", ", tự vào"));
        item.canJoin = JsonBool(a, "canJoin");
        ads.push_back(std::move(item));
    }
    const auto& own = Part(j, "ownAd");
    SyncField(b, &PartyOptionsRmlModel::loading, "loading", false);
    SyncField(b, &PartyOptionsRmlModel::on, "on", on);
    SyncField(b, &PartyOptionsRmlModel::canPassword, "can_password",
              on && !JsonBool(j, "hasParty") && JsonBool(j, "allowPasswordJoin"));
    SyncField(b, &PartyOptionsRmlModel::isLeader, "is_leader", on && JsonBool(j, "isLeader"));
    SyncField(b, &PartyOptionsRmlModel::hasOwnAd, "has_own_ad", !own.empty());
    SyncField(b, &PartyOptionsRmlModel::answerText, "answer_text",
              Rml::String(on ? JsonBoth(Part(j, "notice"), "message")
                             : std::string(Tx("Quick party is turned off on this server.",
                                              "Tính năng Tổ đội nhanh hiện đang tắt."))));
    if (b.GetModel().spotInput.empty())
    {
        const auto& spots = JsonList(j, "huntingSpots");
        const std::string first = !spots.empty() && spots[0].is_string() ? spots[0].get<std::string>() : std::string{};
        SyncField(b, &PartyOptionsRmlModel::spotInput, "spot_input", Rml::String(JsonStr(own, "spotName", first)));
    }
    SyncField(b, &PartyOptionsRmlModel::noAds, "no_ads", ads.empty());
    SyncField(b, &PartyOptionsRmlModel::ads, "ads", std::move(ads));
    return true;
}

namespace
{
std::string Clock(int seconds)
{
    char text[16];
    std::snprintf(text, sizeof(text), "%d:%02d", seconds / 60, seconds % 60);
    return text;
}

std::string Count(const nlohmann::json& obj, const char* key)
{
    return std::to_string(JsonInt(obj, key));
}

// Translates English weekday names from the server's Arena schedule ("Sat, Sun", "Saturday", "Sat 20:00") for Vietnamese UI.
std::string LocalizeScheduleDays(const std::string& raw, bool allowNumeric = false)
{
    if (raw.empty() || !IsVietnamese())
        return raw;

    static const std::pair<const char*, const char*> kDayMap[] = {
        {"sunday", "Chủ Nhật"}, {"sun", "Chủ Nhật"},
        {"monday", "Thứ Hai"}, {"mon", "Thứ Hai"},
        {"tuesday", "Thứ Ba"}, {"tue", "Thứ Ba"},
        {"wednesday", "Thứ Tư"}, {"wed", "Thứ Tư"},
        {"thursday", "Thứ Năm"}, {"thu", "Thứ Năm"},
        {"friday", "Thứ Sáu"}, {"fri", "Thứ Sáu"},
        {"saturday", "Thứ Bảy"}, {"sat", "Thứ Bảy"},
        {"everyday", "mỗi ngày"}, {"daily", "mỗi ngày"},
    };
    static const char* const kNumericDays[7] = {
        "Chủ Nhật", "Thứ Hai", "Thứ Ba", "Thứ Tư", "Thứ Năm", "Thứ Sáu", "Thứ Bảy",
    };

    const auto lowerToken = [](const std::string& s, std::size_t from, std::size_t to) {
        std::string text;
        text.reserve(to - from);
        for (std::size_t k = from; k < to; ++k)
            text.push_back(static_cast<char>(std::tolower(static_cast<unsigned char>(s[k]))));
        return text;
    };

    std::string out;
    out.reserve(raw.size() * 2);
    std::size_t i = 0;
    while (i < raw.size())
    {
        if (!std::isalnum(static_cast<unsigned char>(raw[i])))
        {
            out.push_back(raw[i++]);
            continue;
        }
        std::size_t end = i;
        while (end < raw.size() && std::isalnum(static_cast<unsigned char>(raw[end])))
            ++end;
        const std::string token = lowerToken(raw, i, end);
        if (token == "every")
        {
            std::size_t ws = end;
            while (ws < raw.size() && std::isspace(static_cast<unsigned char>(raw[ws])))
                ++ws;
            if (ws > end)
            {
                std::size_t nextEnd = ws;
                while (nextEnd < raw.size() && std::isalnum(static_cast<unsigned char>(raw[nextEnd])))
                    ++nextEnd;
                if (lowerToken(raw, ws, nextEnd) == "day")
                {
                    out += "mỗi ngày";
                    i = nextEnd;
                    continue;
                }
            }
        }
        const char* mapped = nullptr;
        for (const auto& entry : kDayMap)
        {
            if (token == entry.first)
            {
                mapped = entry.second;
                break;
            }
        }
        if (mapped == nullptr && allowNumeric && token.size() == 1 && token[0] >= '0' && token[0] <= '6')
            mapped = kNumericDays[token[0] - '0'];
        if (mapped != nullptr)
            out += mapped;
        else
            out.append(raw, i, end - i);
        i = end;
    }
    return out;
}

std::string GuildWarStatus(const nlohmann::json& war)
{
    const std::string a = JsonStr(war, "guildA", "?");
    const std::string b = JsonStr(war, "guildB", "?");
    const auto guild = [&a, &b](int side) { return side == 1 ? a : b; };
    if (JsonBool(war, "running"))
    {
        const std::string score = a + " " + Count(war, "scoreA") + " : " + Count(war, "scoreB") + " " + b;
        const int side = JsonInt(war, "side");
        if (JsonBool(war, "ended"))
        {
            const int winner = JsonInt(war, "winner");
            const std::string result = winner == 0 ? std::string(Tx("Draw", "Hoà"))
                : side == 0 ? Fill(Tx("%s won", "%s thắng"), {winner > 0 ? a : b})
                : (winner > 0) == (side == 1) ? std::string(Tx("Victory", "Thắng")) : std::string(Tx("Defeat", "Thua"));
            return result + " - " + score;
        }
        std::string flags;
        for (const auto& flag : JsonList(war, "flags"))
        {
            const int owner = JsonInt(flag, "owner");
            const int taking = JsonInt(flag, "taking");
            flags += " (" + Count(flag, "x") + "," + Count(flag, "y") + ") " + (owner ? guild(owner) : "-");
            if (taking)
                flags += ">" + guild(taking) + " " + Count(flag, "seconds") + "s";
        }
        return score + " - " + Tx("flags", "cờ") + flags + " - " + Clock(JsonInt(war, "secondsLeft"))
               + (side ? Tx(" - you: ", " - bạn: ") + guild(side) : "");
    }
    if (JsonInt(war, "waiting") > 0)
        return Fill(Tx("%s more matches to come.", "Còn %s trận nữa."), {Count(war, "waiting")});
    const std::string next = LocalizeScheduleDays(JsonStr(war, "nextSydney"));
    if (next.empty())
        return Tx("No guild war planned.", "Chưa có lịch bang chiến.");
    std::string signedUp;
    for (const auto& entry : JsonList(war, "guilds"))
        signedUp += (signedUp.empty() ? "" : ", ") + JsonStr(entry, "name") + " (" + Count(entry, "count") + ")";
    return Fill(Tx("Next: %s server time (in %s). Signed up: %s.", "Lần tới: %s giờ server (còn %s). Đã đăng ký: %s."),
                {next, Clock(JsonInt(war, "secondsToStart")), signedUp.empty() ? std::string(Tx("none yet", "chưa có")) : signedUp});
}

ArenaSectionItem GuildWarSection(const nlohmann::json& war)
{
    ArenaSectionItem section;
    section.head = Tx("Guild war", "Bang chiến");
    section.rules = Fill(
        Tx("Valley of Loren, %s at %s (server time). Members of a guild sign up; a guild needs %s in the Arena at the start. A kill is "
           "a point; hold a flag alone for %s s to take it, and every held flag keeps giving points. Winners +15 Arena points, "
           "others +4.",
           "Thung lũng Loren, %s lúc %s (giờ server). Thành viên bang đăng ký; bang cần %s người có mặt trong Đấu trường lúc bắt "
           "đầu. Hạ một người được một điểm; đứng một mình ở cờ %s giây để chiếm, cờ đang giữ liên tục cho điểm. Bang thắng +15 "
           "điểm Đấu trường, bang thua +4."),
        {LocalizeScheduleDays(JsonStr(war, "days"), true), JsonStr(war, "times"), Count(war, "minMembers"), Count(war, "captureSeconds")});
    section.status = GuildWarStatus(war);
    if (const std::string champion = JsonStr(war, "champion"); !champion.empty())
        section.lines.push_back({Fill(Tx("Guild war champion of the week: %s", "Vô địch bang chiến tuần này: %s"), {champion})});
    if (JsonBool(war, "running"))
        return section;
    const bool signedUp = JsonBool(war, "signedUp");
    const bool open = JsonBool(war, "signupOpen");
    section.button = signedUp ? Rml::String(Fill(Tx("Cancel (for %s)", "Huỷ (cho %s)"), {JsonStr(war, "myGuild")}))
        : open ? Tx("Fight for my guild", "Chiến đấu cho bang của tôi") : Tx("The sign-up is closed", "Đăng ký đã đóng");
    section.action = signedUp ? 10 : 9;
    section.enabled = signedUp || open;
    return section;
}

std::string RoyaleStatus(const nlohmann::json& royale)
{
    if (!JsonBool(royale, "running"))
    {
        const std::string next = LocalizeScheduleDays(JsonStr(royale, "nextSydney"));
        return next.empty() ? std::string(Tx("No match planned.", "Chưa có lịch đấu."))
            : Fill(Tx("Next match: %s server time (in %s). Signed up: %s (at least %s).",
                      "Trận tiếp theo: %s giờ server (còn %s). Đã đăng ký: %s (tối thiểu %s)."),
                   {next, Clock(JsonInt(royale, "secondsToStart")), Count(royale, "signups"), Count(royale, "minPlayers")});
    }
    if (JsonBool(royale, "ended"))
    {
        const int place = JsonInt(royale, "place");
        const std::string result = place == 1 ? std::string(Tx("You won! ", "Bạn thắng! "))
            : place > 1 ? Fill(Tx("Place %s of %s. ", "Hạng %s/%s. "), {std::to_string(place), Count(royale, "total")}) : std::string();
        return result + Tx("Winner: ", "Người thắng: ") + JsonStr(royale, "winner", "-");
    }
    std::string me;
    if (JsonBool(royale, "fighter"))
    {
        const double dx = Hero != nullptr ? Hero->PositionX - JsonInt(royale, "zoneX") : 0;
        const double dy = Hero != nullptr ? Hero->PositionY - JsonInt(royale, "zoneY") : 0;
        const double radius = JsonInt(royale, "zoneRadius");
        me = !JsonBool(royale, "alive") ? Tx(" - you are out", " - bạn đã bị loại")
            : dx * dx + dy * dy <= radius * radius ? Tx(" - you are in the zone", " - bạn trong vùng an toàn")
                                                   : Tx(" - OUTSIDE THE ZONE", " - NGOÀI VÙNG AN TOÀN");
    }
    return Fill(Tx("%s left - zone (%s, %s) radius %s, last (%s, %s) - %s", "Còn %s - vùng (%s, %s) bán kính %s, cuối cùng (%s, %s) - %s"),
                {Count(royale, "left"), Count(royale, "zoneX"), Count(royale, "zoneY"), Count(royale, "zoneRadius"),
                 Count(royale, "finalX"), Count(royale, "finalY"), Clock(JsonInt(royale, "secondsLeft"))})
           + me;
}

ArenaSectionItem RoyaleSection(const nlohmann::json& royale)
{
    ArenaSectionItem section;
    section.head = Tx("Battle royale", "Đấu sinh tồn");
    section.rules = Fill(
        Tx("Lorencia, every day at %s (server time). One life, everyone against everyone; the safe zone shrinks and outside it (and in "
           "town) you lose health. The last one standing wins 20 Arena points, everyone else 2.",
           "Lorencia, mỗi ngày lúc %s (giờ server). Một mạng, ai cũng là đối thủ; vùng an toàn thu nhỏ dần, ra ngoài vùng (và "
           "trong thị trấn) sẽ mất máu. Người cuối cùng còn đứng được 20 điểm Đấu trường, những người khác 2."),
        {JsonStr(royale, "times")});
    section.status = RoyaleStatus(royale);
    if (JsonBool(royale, "running"))
        return section;
    const bool signedUp = JsonBool(royale, "signedUp");
    const bool open = JsonBool(royale, "signupOpen");
    section.button = signedUp ? Tx("Cancel my sign-up", "Huỷ đăng ký")
        : open ? Tx("Sign up", "Đăng ký") : Tx("Opens shortly before the start", "Mở ngay trước giờ đấu");
    section.action = signedUp ? 8 : 7;
    section.enabled = signedUp || open;
    return section;
}

ArenaSectionItem TeamSection(const nlohmann::json& team)
{
    const bool running = JsonBool(team, "running");
    const int side = JsonInt(team, "side");
    const auto fighting = JsonList(team, "teamA").size();
    const std::string size = running && fighting > 0 ? std::to_string(fighting) : Count(team, "size");
    const std::string least = Count(team, "minSize");
    const std::string score = Fill(Tx("Red %s : %s Blue", "Đỏ %s : %s Xanh"), {Count(team, "scoreA"), Count(team, "scoreB")});
    ArenaSectionItem section;
    section.head = Fill(Tx("Team battle %sv%s", "Đấu đội %sv%s"), {size, size});
    section.rules = Fill(
        Tx("Valley of Loren: the most kills in %s minutes, or %s kills first, wins. Queue alone or as a party (the leader queues "
           "it). After a minute of waiting a %sv%s may start.",
           "Thung lũng Loren: đội hạ nhiều hơn trong %s phút, hoặc đủ %s mạng trước, sẽ thắng. Xếp hàng một mình hoặc cả nhóm "
           "(trưởng nhóm xếp). Chờ quá một phút có thể đấu %sv%s."),
        {Count(team, "minutes"), Count(team, "killsToWin"), least, least});
    if (side != 0)
    {
        const int winner = JsonInt(team, "winner");
        section.status = JsonBool(team, "ended")
            ? (winner == 0 ? Tx("Draw", "Hoà") : (winner == 1) == (side == 1) ? Tx("Victory", "Thắng") : Tx("Defeat", "Thua")) + " - " + score
            : score + " - " + Clock(JsonInt(team, "secondsLeft")) + " - "
                  + (side == 1 ? Tx("you: Red", "bạn: Đỏ") : Tx("you: Blue", "bạn: Xanh"));
        for (const char* key : {"teamA", "teamB"})
        {
            std::string names;
            for (const auto& fighter : JsonList(team, key))
                names += (names.empty() ? "" : ", ") + JsonStr(fighter, "name") + " (" + Count(fighter, "kills") + ")";
            section.lines.push_back({(key[4] == 'A' ? Tx("Red: ", "Đỏ: ") : Tx("Blue: ", "Xanh: ")) + names});
        }
        return section;
    }
    if (running)
        section.status = Tx("A battle is being fought: ", "Đang có trận đấu: ") + score;
    const bool queued = JsonBool(team, "queued");
    section.button = queued ? Rml::String(Fill(Tx("Leave the team queue (%s waiting)", "Rời hàng chờ đấu đội (%s người chờ)"), {Count(team, "waiting")}))
        : running ? Tx("Queue for the next team battle", "Xếp hàng trận đấu đội tiếp theo")
                  : Tx("Find a team battle", "Tìm trận đấu đội");
    section.action = queued ? 6 : 5;
    section.enabled = true;
    return section;
}

ArenaSectionItem RankedSection(const nlohmann::json& ranked)
{
    ArenaSectionItem section;
    section.head = Tx("Ranked 1v1 (best of 3)", "Đấu xếp hạng 1v1 (thắng 2 trong 3)");
    section.rules = Fill(Tx("Rating %s - %s wins, %s losses - this week %s / %s", "Điểm %s - thắng %s, thua %s - tuần này %s / %s"),
                         {Count(ranked, "rating"), Count(ranked, "wins"), Count(ranked, "losses"), Count(ranked, "weekWins"),
                          Count(ranked, "weekLosses")});
    const auto list = [&section, &ranked](const char* key, const std::string& head, const char* wins, const char* losses) {
        const auto& rows = JsonList(ranked, key);
        if (rows.empty())
            return;
        section.lines.push_back({head});
        int place = 0;
        for (const auto& row : rows)
            section.lines.push_back({std::to_string(++place) + ". " + JsonStr(row, "name") + " (" + JsonStr(row, "className") + ") - "
                                     + Count(row, "rating") + " - " + Count(row, wins) + "/" + Count(row, losses)});
    };
    list("week", Tx("This week (server time, from Monday)", "Tuần này (giờ server, từ thứ Hai)"), "weekWins", "weekLosses");
    list("top", Tx("All time", "Mọi thời điểm"), "wins", "losses");
    const bool inDuel = JsonBool(ranked, "inDuel");
    const bool queued = JsonBool(ranked, "queued");
    section.button = inDuel ? Tx("In a duel...", "Đang đấu...")
        : queued ? Rml::String(Fill(Tx("Leave the queue (%s waiting)", "Rời hàng chờ (%s người chờ)"), {Count(ranked, "waiting")}))
                 : Tx("Find a 1v1 opponent", "Tìm đối thủ 1v1");
    section.action = queued ? 3 : 2;
    section.enabled = !inDuel;
    return section;
}

// The shop of the home server: the points and the prices. Buying isn't offered here yet.
ArenaSectionItem ShopSection(const nlohmann::json& shop)
{
    ArenaSectionItem section;
    section.head = Tx("Arena points shop", "Cửa hàng điểm Đấu trường");
    section.rules = Fill(Tx("You have %s Arena points (ranked 1v1: win 5, loss 2; team battle: win 8, loss 3; battle royale: winner "
                            "20, others 2; up to 100 a day).",
                            "Bạn có %s điểm Đấu trường (xếp hạng 1v1: thắng 5, thua 2; đấu đội: thắng 8, thua 3; sinh tồn: người "
                            "thắng 20, còn lại 2; tối đa 100 mỗi ngày)."),
                         {Count(shop, "points")});
    return section;
}
} // namespace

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
    SyncField(m_View.Binder(), &ArenaRmlModel::answerText, "answer_text", Rml::String());
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    m_AskedAt = std::chrono::steady_clock::now();
    Send(0);
}

void CHnmoArenaWindow::Send(std::uint8_t action, std::uint8_t index)
{
    if (m_CommandSenderForTesting)
        m_CommandSenderForTesting(action, index);
    else if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoArenaTravelRequest(action, index);
}

void CHnmoArenaWindow::PressShopItem(int index)
{
    if (!m_ShopReady || index < 0 || index >= static_cast<int>(m_Shop.size()) || m_Shop[index].price > m_Points)
        return;
    m_Buying = index;
    ShowShop();
}

void CHnmoArenaWindow::Confirm()
{
    if (!m_ShopReady || m_Buying < 0)
        return;
    const auto index = static_cast<std::uint8_t>(m_Buying);
    m_ShopReady = false; // one purchase at a time
    m_Buying = -1;
    ShowShop();
    Send(4, index);
}

void CHnmoArenaWindow::Back()
{
    m_Buying = -1;
    ShowShop();
}

// Whether every item, its price and the points were there; nothing is for sale otherwise.
bool CHnmoArenaWindow::ReadShop(const nlohmann::json& shop)
{
    MoneyAnswer read;
    m_Points = read.Number(shop, "points");
    m_Shop.clear();
    for (const auto& entry : read.List(shop, "items"))
    {
        ShopItem item{read.Both(entry, "Name"), read.Number(entry, "Price")};
        if (const auto level = read.Number(entry, "Level"); level > 0)
            item.name += " +" + std::to_string(level);
        // A purchase names the item by one byte, its place in this list.
        if (read.Number(entry, "index") != static_cast<std::int64_t>(m_Shop.size()) || m_Shop.size() > 255)
            read.Refuse();
        m_Shop.push_back(std::move(item));
    }
    if (!read.Readable())
        m_Shop.clear();
    return read.Readable();
}

void CHnmoArenaWindow::ShowShop()
{
    auto& b = m_View.Binder();
    std::vector<ArenaShopRowItem> rows;
    for (const ShopItem& item : m_Shop)
        rows.push_back({static_cast<int>(rows.size()), item.name, Fill(Tx("%s points", "%s điểm"), {Grouped(item.price)}),
                        m_ShopReady && item.price <= m_Points});
    SyncField(b, &ArenaRmlModel::confirming, "confirming", m_Buying >= 0);
    SyncField(b, &ArenaRmlModel::confirmText, "confirm_text",
              m_Buying < 0 ? Rml::String()
                           : Rml::String(Fill(Tx("Buy %s for %s Arena points?", "Mua %s với giá %s điểm Đấu trường?"),
                                              {m_Shop[m_Buying].name, Grouped(m_Shop[m_Buying].price)})));
    SyncField(b, &ArenaRmlModel::shop, "shop", std::move(rows));
}

void CHnmoArenaWindow::Close()
{
    m_Open = false;
    m_Buying = -1;
    ShowShop();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoArenaWindow::Tick(std::chrono::steady_clock::time_point now)
{
    if (!m_Open || !m_InArena || now - m_AskedAt < std::chrono::seconds(2))
        return;
    m_AskedAt = now;
    Send(0);
}

void CHnmoArenaWindow::BindModel(Rml::DataModelConstructor& c, ArenaRmlModel& model)
{
    RegisterCommunityLine(c);
    auto sectionStruct = c.RegisterStruct<ArenaSectionItem>();
    sectionStruct.RegisterMember("head", &ArenaSectionItem::head);
    sectionStruct.RegisterMember("rules", &ArenaSectionItem::rules);
    sectionStruct.RegisterMember("status", &ArenaSectionItem::status);
    sectionStruct.RegisterMember("button", &ArenaSectionItem::button);
    sectionStruct.RegisterMember("action", &ArenaSectionItem::action);
    sectionStruct.RegisterMember("enabled", &ArenaSectionItem::enabled);
    sectionStruct.RegisterMember("lines", &ArenaSectionItem::lines);
    c.RegisterArray<std::vector<ArenaSectionItem>>();
    auto shopStruct = c.RegisterStruct<ArenaShopRowItem>();
    shopStruct.RegisterMember("index", &ArenaShopRowItem::index);
    shopStruct.RegisterMember("name", &ArenaShopRowItem::name);
    shopStruct.RegisterMember("price", &ArenaShopRowItem::price);
    shopStruct.RegisterMember("enabled", &ArenaShopRowItem::enabled);
    c.RegisterArray<std::vector<ArenaShopRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("title", &model.title);
    c.Bind("intro_text", &model.introText);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("answer_text", &model.answerText);
    c.Bind("travel_text", &model.travelText);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("sections", &model.sections);
    c.Bind("confirming", &model.confirming);
    c.Bind("confirm_text", &model.confirmText);
    c.Bind("buy_label", &model.buyLabel);
    c.Bind("back_label", &model.backLabel);
    c.Bind("shop", &model.shop);

    c.BindEventCallback("ar_buy", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            PressShopItem(args[0].Get<int>(-1));
    });
    c.BindEventCallback("ar_confirm", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Confirm(); });
    c.BindEventCallback("ar_back", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Back(); });
    c.BindEventCallback("ar_act", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        const int action = args.empty() ? 0 : args[0].Get<int>();
        // Only joining and leaving: travelling (1) isn't this window's, and buying (4) asks first.
        if (action == 2 || action == 3 || (action >= 5 && action <= 10))
            Send(static_cast<std::uint8_t>(action));
    });
    c.BindEventCallback("ar_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoArenaWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &ArenaRmlModel::title, "title", Tx("Arena", "Đấu trường"));
    SyncField(b, &ArenaRmlModel::introText, "intro_text",
              Tx("Battles across servers and seasons. Everyone plays an arena character of their class with the same level, stats "
                 "and gear; your own character and items stay at home.",
                 "Đấu giữa các server và season. Mọi người dùng nhân vật đấu trường cùng class với cùng cấp, chỉ số và trang bị; "
                 "nhân vật và đồ của bạn ở lại server nhà."));
    SyncField(b, &ArenaRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &ArenaRmlModel::buyLabel, "buy_label", Tx("Buy", "Mua"));
    SyncField(b, &ArenaRmlModel::backLabel, "back_label", Tx("Back", "Quay lại"));
    SyncField(b, &ArenaRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoArenaWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    if (JsonBool(j, "open"))
    {
        // The Arena's herald was spoken to.
        if (!m_Open)
            Open();
        return true;
    }
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    m_InArena = JsonBool(j, "inArena");
    const auto part = [&j](const char* key) { return j.contains(key) && j[key].is_object(); };
    std::vector<ArenaSectionItem> sections;
    if (part("guildWar"))
        sections.push_back(GuildWarSection(j["guildWar"]));
    if (part("royale"))
        sections.push_back(RoyaleSection(j["royale"]));
    if (part("team"))
        sections.push_back(TeamSection(j["team"]));
    if (part("ranked"))
        sections.push_back(RankedSection(j["ranked"]));
    if (part("shop"))
        sections.push_back(ShopSection(j["shop"]));
    m_Buying = -1;
    m_ShopReady = part("shop") && ReadShop(j["shop"]);
    if (!m_ShopReady)
        m_Shop.clear();
    ShowShop();
    SyncField(b, &ArenaRmlModel::loading, "loading", false);
    SyncField(b, &ArenaRmlModel::travelText, "travel_text",
              m_InArena ? Tx("To go home, leave the game and choose your own server in the server list.",
                             "Để về nhà, hãy thoát ra và chọn server của bạn trong danh sách server.")
                        : Tx("To fight, leave the game and choose the Arena in the server list, when it is open.",
                             "Để thi đấu, hãy thoát ra và chọn Đấu trường trong danh sách server khi Đấu trường mở."));
    if (const std::string message = JsonStr(j, "message"); !message.empty())
        SyncField(b, &ArenaRmlModel::answerText, "answer_text", Rml::String(message));
    else if (part("shop") && !m_ShopReady)
        SyncField(b, &ArenaRmlModel::answerText, "answer_text", UnreadableAnswer());
    SyncField(b, &ArenaRmlModel::sections, "sections", std::move(sections));
    return true;
}
} // namespace mu::ui::hnmo
