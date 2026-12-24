#include "stdafx.h"
#include "UI/Hnmo/HnmoGiftBoxWindow.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <ctime>

namespace mu::ui::hnmo
{
namespace
{
constexpr std::uint8_t kStateSubCode = 0x28;
constexpr std::size_t kJsonOffset = 9;       // C2, length (2), F5, sub code, request number (4)
constexpr std::size_t kMaxRequestBytes = 247; // the packet's length is one byte

// "2026-12-24T09:15:00Z" of the server in the time of this computer; the text itself when it isn't one.
std::string LocalTime(const std::string& utc)
{
    int year = 0;
    int month = 0;
    int day = 0;
    int hour = 0;
    int minute = 0;
    int second = 0;
    if (std::sscanf(utc.c_str(), "%d-%d-%dT%d:%d:%d", &year, &month, &day, &hour, &minute, &second) != 6)
        return utc;
    const std::chrono::year_month_day date{std::chrono::year(year), std::chrono::month(static_cast<unsigned>(month)),
                                           std::chrono::day(static_cast<unsigned>(day))};
    if (!date.ok())
        return utc;
    // The calendar of <chrono>: the C library has no function for a UTC time on every system.
    const std::time_t time = std::chrono::system_clock::to_time_t(
        std::chrono::sys_days(date) + std::chrono::hours(hour) + std::chrono::minutes(minute) + std::chrono::seconds(second));
    std::tm local{};
    if (localtime_s(&local, &time) != 0)
        return utc;
    char text[32];
    std::snprintf(text, sizeof(text), "%02d/%02d/%04d %02d:%02d", local.tm_mday, local.tm_mon + 1,
                  local.tm_year + 1900, local.tm_hour, local.tm_min);
    return text;
}

Rml::String StatusMessage(const std::string& status)
{
    if (status.empty())
        return {};
    if (status == "Applied")
        return Tx("The gift is in your bag or on your account.", "Đã nhận quà vào hành trang hoặc tài khoản.");
    if (status == "AlreadyCollected")
        return Tx("This gift was already collected.", "Thư quà này đã được nhận trước đó.");
    if (status == "InventoryFull" || status == "Full")
        return Tx("Your bag is too full. Make room and try again: nothing was lost.",
                  "Hành trang không đủ ô trống. Hãy dọn chỗ rồi thử lại: phần quà vẫn còn nguyên.");
    if (status == "BalanceFull")
        return Tx("Your Zen or coins are at their limit.", "Số Zen hoặc Xu đã chạm mức tối đa.");
    if (status == "Expired")
        return Tx("This gift has expired.", "Thư quà này đã hết hạn nhận.");
    if (status == "Pending")
        return Tx("The delivery is being confirmed. Refresh in a moment.",
                  "Giao dịch đang chờ xác nhận. Vui lòng làm mới sau ít giây.");
    return Tx("The gift could not be collected right now.", "Không thể nhận quà lúc này.");
}

std::string RewardLine(const nlohmann::json& item)
{
    std::string line = JsonStr(item, "name");
    if (const int level = JsonInt(item, "level"); level > 0)
        line += " +" + std::to_string(level);
    if (JsonInt(item, "excellentOptions") != 0)
        line = std::string(Tx("Excellent ", "Hoàn hảo ")) + line;
    if (JsonBool(item, "skill"))
        line += Tx(" + Skill", " + Kỹ năng");
    if (JsonBool(item, "luck"))
        line += Tx(" + Luck", " + May mắn");
    if (const int option = JsonInt(item, "optionLevel"); option > 0)
        line += Tx(" + Option ", " + Tùy chọn ") + std::to_string(option);
    if (const int count = JsonInt(item, "count", 1); count > 1)
        line += " x" + std::to_string(count);
    return line;
}
} // namespace

CHnmoGiftBoxWindow& CHnmoGiftBoxWindow::Instance()
{
    static CHnmoGiftBoxWindow s_instance;
    return s_instance;
}

void CHnmoGiftBoxWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    ShowStatus({});
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    Refresh();
}

void CHnmoGiftBoxWindow::Close()
{
    m_Open = false;
    // An answer still on its way is read all the same: it may be the one of a claim.
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoGiftBoxWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoGiftBoxWindow::ResetSession()
{
    if (m_Open)
        Close();
    m_Claiming = false;
    m_HasMore = false;
    m_Claimable = false;
    m_Offset = 0;
    m_LetterId.clear();
    m_WaitingRequestId = 0;
    auto& b = m_View.Binder();
    SyncField(b, &GiftBoxRmlModel::loading, "loading", true);
    SyncField(b, &GiftBoxRmlModel::isEmpty, "is_empty", false);
    SyncField(b, &GiftBoxRmlModel::hasDetail, "has_detail", false);
    SyncField(b, &GiftBoxRmlModel::rows, "rows", std::vector<GiftBoxRowItem>{});
    SyncField(b, &GiftBoxRmlModel::rewards, "rewards", std::vector<GiftBoxRewardItem>{});
    ShowStatus({});
    SyncButtons();
}

void CHnmoGiftBoxWindow::Tick(std::optional<std::chrono::steady_clock::time_point> nowOverride)
{
    if (m_WaitingRequestId == 0
        || nowOverride.value_or(std::chrono::steady_clock::now()) - m_RequestStartedAt < kRequestTimeout)
        return;
    m_WaitingRequestId = 0;
    m_Claiming = false;
    SyncField(m_View.Binder(), &GiftBoxRmlModel::loading, "loading", false);
    ShowStatus(Tx("Your mailbox did not answer. Please refresh.", "Hộp thư chưa trả lời. Vui lòng làm mới."));
    SyncButtons();
}

bool CHnmoGiftBoxWindow::Send(const char* action, int offset, const std::string& letterId)
{
    if (m_WaitingRequestId != 0 || (!m_RequestSenderForTesting && SocketClient == nullptr))
        return false;
    nlohmann::json request{{"action", action}, {"offset", offset}, {"language", IsVietnamese() ? "vi" : "en"}};
    if (!letterId.empty())
        request["letterId"] = letterId;
    const std::string json = request.dump();
    if (json.size() > kMaxRequestBytes)
        return false;
    if (++m_LastRequestId == 0)
        ++m_LastRequestId;
    m_WaitingRequestId = m_LastRequestId;
    m_RequestStartedAt = std::chrono::steady_clock::now();
    SyncButtons();
    if (m_RequestSenderForTesting)
        m_RequestSenderForTesting(m_WaitingRequestId, json);
    else
        SocketClient->ToGameServer()->SendHnmoGiftBoxRequest(m_WaitingRequestId, Utf8ToU16(json).c_str());
    return true;
}

void CHnmoGiftBoxWindow::Refresh()
{
    Send("state", m_Offset, m_LetterId);
}

void CHnmoGiftBoxWindow::Choose(const std::string& letterId)
{
    if (Send("state", m_Offset, letterId))
        ShowStatus({});
}

void CHnmoGiftBoxWindow::Claim()
{
    if (m_Claimable && !m_LetterId.empty() && Send("collect", m_Offset, m_LetterId))
    {
        m_Claiming = true;
        ShowStatus(Tx("Collecting...", "Đang nhận..."));
    }
}

void CHnmoGiftBoxWindow::ShowPage(int step)
{
    if ((step < 0 && m_Offset <= 0) || (step > 0 && !m_HasMore))
        return;
    if (Send("state", std::max(0, m_Offset + step * kPageSize), {}))
        ShowStatus({});
}

void CHnmoGiftBoxWindow::BindModel(Rml::DataModelConstructor& c, GiftBoxRmlModel& model)
{
    auto row = c.RegisterStruct<GiftBoxRowItem>();
    row.RegisterMember("id", &GiftBoxRowItem::id);
    row.RegisterMember("title", &GiftBoxRowItem::title);
    row.RegisterMember("state", &GiftBoxRowItem::state);
    row.RegisterMember("sent", &GiftBoxRowItem::sent);
    row.RegisterMember("chosen", &GiftBoxRowItem::chosen);
    c.RegisterArray<std::vector<GiftBoxRowItem>>();
    auto reward = c.RegisterStruct<GiftBoxRewardItem>();
    reward.RegisterMember("line", &GiftBoxRewardItem::line);
    c.RegisterArray<std::vector<GiftBoxRewardItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("busy", &model.busy);
    c.Bind("has_detail", &model.hasDetail);
    c.Bind("has_status", &model.hasStatus);
    c.Bind("can_claim", &model.canClaim);
    c.Bind("has_previous", &model.hasPrevious);
    c.Bind("has_next", &model.hasNext);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("detail_title", &model.detailTitle);
    c.Bind("detail_times", &model.detailTimes);
    c.Bind("detail_message", &model.detailMessage);
    c.Bind("status_text", &model.statusText);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("previous_label", &model.previousLabel);
    c.Bind("next_label", &model.nextLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);
    c.Bind("rewards", &model.rewards);

    c.BindEventCallback("gb_choose", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            Choose(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("gb_claim", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Claim(); });
    c.BindEventCallback("gb_previous",
                        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowPage(-1); });
    c.BindEventCallback("gb_next",
                        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowPage(1); });
    c.BindEventCallback("gb_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        ShowStatus({});
        Refresh();
    });
    c.BindEventCallback("gb_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoGiftBoxWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &GiftBoxRmlModel::title, "title", Tx("Mailbox / Gift Box (Alt+G)", "Hộp thư quà tặng (Alt+G)"));
    SyncField(b, &GiftBoxRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &GiftBoxRmlModel::emptyLabel, "empty_label", Tx("No gift letters yet.", "Chưa có thư quà nào."));
    SyncField(b, &GiftBoxRmlModel::claimLabel, "claim_label", Tx("Collect", "Nhận quà"));
    SyncField(b, &GiftBoxRmlModel::previousLabel, "previous_label", Tx("Previous", "Trang trước"));
    SyncField(b, &GiftBoxRmlModel::nextLabel, "next_label", Tx("Next", "Trang sau"));
    SyncField(b, &GiftBoxRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &GiftBoxRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

void CHnmoGiftBoxWindow::ShowStatus(const Rml::String& text)
{
    auto& b = m_View.Binder();
    SyncField(b, &GiftBoxRmlModel::hasStatus, "has_status", !text.empty());
    SyncField(b, &GiftBoxRmlModel::statusText, "status_text", text);
}

void CHnmoGiftBoxWindow::SyncButtons()
{
    auto& b = m_View.Binder();
    const bool busy = m_WaitingRequestId != 0;
    SyncField(b, &GiftBoxRmlModel::busy, "busy", busy);
    SyncField(b, &GiftBoxRmlModel::canClaim, "can_claim", m_Claimable && !busy);
    SyncField(b, &GiftBoxRmlModel::hasPrevious, "has_previous", m_Offset > 0);
    SyncField(b, &GiftBoxRmlModel::hasNext, "has_next", m_HasMore);
}

bool CHnmoGiftBoxWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size <= kJsonOffset || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != kStateSubCode)
        return false;
    const std::uint32_t requestId = static_cast<std::uint32_t>(data[5]) | static_cast<std::uint32_t>(data[6]) << 8
                                    | static_cast<std::uint32_t>(data[7]) << 16
                                    | static_cast<std::uint32_t>(data[8]) << 24;
    if (requestId == 0 || requestId != m_WaitingRequestId)
        return false; // an answer nobody waits for any more, such as one to the character before

    const char* begin = reinterpret_cast<const char*>(data + kJsonOffset);
    const std::string text(begin, std::find(begin, reinterpret_cast<const char*>(data + size), '\0'));
    const auto state = nlohmann::json::parse(text, nullptr, false);
    if (!state.is_object() || !state.contains("letters") || !state["letters"].is_array())
        return false; // the wait runs out and the window says so

    m_WaitingRequestId = 0;
    m_View.Ensure();
    RefreshLabels();

    const bool hasDetail = state.contains("detail") && state["detail"].is_object();
    const nlohmann::json detail = hasDetail ? state["detail"] : nlohmann::json::object();
    m_Offset = std::max(0, JsonInt(state, "offset"));
    m_HasMore = JsonBool(state, "hasMore");
    m_LetterId = JsonStr(detail, "id");
    m_Claimable = hasDetail && !m_LetterId.empty() && !JsonBool(detail, "collected", true)
                  && !JsonBool(detail, "expired", true);

    std::vector<GiftBoxRowItem> rows;
    for (const auto& letter : state["letters"])
    {
        GiftBoxRowItem row;
        row.id = JsonStr(letter, "id");
        row.title = JsonStr(letter, "title");
        row.state = JsonBool(letter, "collected") ? Tx("Collected", "Đã nhận")
                    : JsonBool(letter, "expired") ? Tx("Expired", "Hết hạn")
                                                  : Tx("Ready", "Chờ nhận");
        row.sent = LocalTime(JsonStr(letter, "sentAtUtc"));
        row.chosen = !row.id.empty() && row.id == m_LetterId;
        rows.push_back(std::move(row));
    }

    std::vector<GiftBoxRewardItem> rewards;
    if (const auto coins = JsonLong(detail, "coins"); coins > 0 && ShowsCoins())
        rewards.push_back({Grouped(coins) + " " + CoinName(JsonStr(detail, "coinType"))});
    if (const auto zen = JsonLong(detail, "zen"); zen > 0)
        rewards.push_back({Grouped(zen) + " Zen"});
    if (detail.contains("items") && detail["items"].is_array())
    {
        for (const auto& item : detail["items"])
            rewards.push_back({RewardLine(item)});
    }

    std::string times = Tx("Sent: ", "Ngày gửi: ") + LocalTime(JsonStr(detail, "sentAtUtc"));
    if (const std::string expires = JsonStr(detail, "expiresAtUtc"); !expires.empty())
        times += Tx("   Expires: ", "   Hết hạn: ") + LocalTime(expires);
    if (const std::string receiver = JsonStr(detail, "collectedBy"); !receiver.empty())
        times += Tx("   Collected by ", "   Đã nhận bởi ") + receiver;

    const std::string firstLetter = rows.empty() ? std::string() : rows.front().id;
    auto& b = m_View.Binder();
    SyncField(b, &GiftBoxRmlModel::loading, "loading", false);
    SyncField(b, &GiftBoxRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &GiftBoxRmlModel::rows, "rows", std::move(rows));
    SyncField(b, &GiftBoxRmlModel::hasDetail, "has_detail", hasDetail);
    SyncField(b, &GiftBoxRmlModel::detailTitle, "detail_title", JsonStr(detail, "title"));
    SyncField(b, &GiftBoxRmlModel::detailTimes, "detail_times", times);
    SyncField(b, &GiftBoxRmlModel::detailMessage, "detail_message", JsonStr(detail, "message"));
    SyncField(b, &GiftBoxRmlModel::rewards, "rewards", std::move(rewards));

    const std::string status = JsonStr(state, "status");
    if (m_Claiming || !status.empty())
        ShowStatus(StatusMessage(status));
    const bool applied = m_Claiming && status == "Applied";
    m_Claiming = false;
    SyncButtons();

    if (applied && SocketClient != nullptr && !m_RequestSenderForTesting)
        SocketClient->ToGameServer()->SendCashShopPointInfoRequest();
    if (!hasDetail && !firstLetter.empty() && m_Open)
        Send("state", m_Offset, firstLetter); // the first letter opens by itself, as in the web game
    return true;
}
} // namespace mu::ui::hnmo
