#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup3Windows.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <cstdlib>

namespace mu::ui::hnmo
{
namespace
{
void RegisterLineItem(Rml::DataModelConstructor& c)
{
    auto lineStruct = c.RegisterStruct<HnmoLineItem>();
    lineStruct.RegisterMember("line", &HnmoLineItem::line);
    c.RegisterArray<std::vector<HnmoLineItem>>();
}
} // namespace

CHnmoWorldBossWindow& CHnmoWorldBossWindow::Instance()
{
    static CHnmoWorldBossWindow s_instance;
    return s_instance;
}

void CHnmoWorldBossWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoWorldBossesRequest();
}

void CHnmoWorldBossWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoWorldBossWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoWorldBossWindow::BindModel(Rml::DataModelConstructor& c, WorldBossesRmlModel& model)
{
    RegisterLineItem(c);
    auto rowStruct = c.RegisterStruct<WorldBossRowItem>();
    rowStruct.RegisterMember("id", &WorldBossRowItem::id);
    rowStruct.RegisterMember("name", &WorldBossRowItem::name);
    rowStruct.RegisterMember("map", &WorldBossRowItem::map);
    rowStruct.RegisterMember("status", &WorldBossRowItem::status);
    rowStruct.RegisterMember("when", &WorldBossRowItem::when);
    rowStruct.RegisterMember("mine", &WorldBossRowItem::mine);
    rowStruct.RegisterMember("alive", &WorldBossRowItem::alive);
    rowStruct.RegisterMember("top", &WorldBossRowItem::top);
    c.RegisterArray<std::vector<WorldBossRowItem>>();

    c.Bind("title", &model.title);
    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("has_owed", &model.hasOwed);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("owed_head", &model.owedHead);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("points_text", &model.pointsText);
    c.Bind("hint_text", &model.hintText);
    c.Bind("rows", &model.rows);
    c.Bind("owed", &model.owed);

    c.BindEventCallback("wb_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoWorldBossesAction(HnmoWorldBossesActionType::ClaimRewards, u"");
    });
    c.BindEventCallback("wb_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoWorldBossWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &WorldBossesRmlModel::title, "title", Tx("World bosses", "Boss thế giới"));
    SyncField(b, &WorldBossesRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &WorldBossesRmlModel::emptyLabel, "empty_label", Tx("No world bosses active.", "Chưa có boss."));
    SyncField(b, &WorldBossesRmlModel::owedHead, "owed_head", Tx("Pending rewards", "Phần thưởng chờ nhận"));
    SyncField(b, &WorldBossesRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &WorldBossesRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoWorldBossWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();

    std::vector<WorldBossRowItem> rows;
    if (j.contains("bosses") && j["bosses"].is_array())
    {
        for (const auto& boss : j["bosses"])
        {
            WorldBossRowItem row;
            row.id = JsonStr(boss, "id");
            row.name = JsonStr(boss, vi ? "nameVi" : "nameEn", JsonStr(boss, "nameEn"));
            row.map = JsonStr(boss, "mapName");
            row.alive = boss.contains("alive") && boss["alive"].is_object();
            row.status = row.alive ? Tx("Alive", "Đang sống") : Tx("Waiting", "Chờ xuất hiện");
            rows.push_back(std::move(row));
        }
    }

    SyncField(b, &WorldBossesRmlModel::loading, "loading", false);
    SyncField(b, &WorldBossesRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &WorldBossesRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoTopRacesWindow& CHnmoTopRacesWindow::Instance()
{
    static CHnmoTopRacesWindow s_instance;
    return s_instance;
}

void CHnmoTopRacesWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoTopRacesRequest();
}

void CHnmoTopRacesWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoTopRacesWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoTopRacesWindow::BindModel(Rml::DataModelConstructor& c, TopRacesRmlModel& model)
{
    RegisterLineItem(c);
    auto rowStruct = c.RegisterStruct<TopRaceRowItem>();
    rowStruct.RegisterMember("id", &TopRaceRowItem::id);
    rowStruct.RegisterMember("title", &TopRaceRowItem::title);
    rowStruct.RegisterMember("about", &TopRaceRowItem::about);
    rowStruct.RegisterMember("time", &TopRaceRowItem::time);
    rowStruct.RegisterMember("when", &TopRaceRowItem::when);
    rowStruct.RegisterMember("mine", &TopRaceRowItem::mine);
    rowStruct.RegisterMember("top", &TopRaceRowItem::top);
    rowStruct.RegisterMember("prizes", &TopRaceRowItem::prizes);
    c.RegisterArray<std::vector<TopRaceRowItem>>();

    c.Bind("title", &model.title);
    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("has_upcoming", &model.hasUpcoming);
    c.Bind("has_history", &model.hasHistory);
    c.Bind("has_owed", &model.hasOwed);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("upcoming_head", &model.upcomingHead);
    c.Bind("history_head", &model.historyHead);
    c.Bind("owed_head", &model.owedHead);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("hint_text", &model.hintText);
    c.Bind("rows", &model.rows);
    c.Bind("upcoming", &model.upcoming);
    c.Bind("history", &model.history);
    c.Bind("owed", &model.owed);

    c.BindEventCallback("tr_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoTopRacesAction(HnmoTopRacesActionType::ClaimRewards, u"");
    });
    c.BindEventCallback("tr_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoTopRacesWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &TopRacesRmlModel::title, "title", Tx("Top races", "Đua top"));
    SyncField(b, &TopRacesRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &TopRacesRmlModel::emptyLabel, "empty_label", Tx("No active races.", "Chưa có đua top."));
    SyncField(b, &TopRacesRmlModel::upcomingHead, "upcoming_head", Tx("Upcoming", "Sắp diễn ra"));
    SyncField(b, &TopRacesRmlModel::historyHead, "history_head", Tx("History", "Lịch sử"));
    SyncField(b, &TopRacesRmlModel::owedHead, "owed_head", Tx("Pending prizes", "Phần thưởng chờ nhận"));
    SyncField(b, &TopRacesRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &TopRacesRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoTopRacesWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();

    std::vector<TopRaceRowItem> rows;
    if (j.contains("races") && j["races"].is_array())
    {
        for (const auto& entry : j["races"])
        {
            TopRaceRowItem row;
            const auto& race = entry.contains("race") ? entry["race"] : entry;
            row.id = JsonStr(race, "id");
            row.title = JsonStr(race, vi ? "titleVi" : "titleEn", JsonStr(race, "titleEn"));
            row.about = JsonStr(race, "kind");
            rows.push_back(std::move(row));
        }
    }

    SyncField(b, &TopRacesRmlModel::loading, "loading", false);
    SyncField(b, &TopRacesRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &TopRacesRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoTimetableWindow& CHnmoTimetableWindow::Instance()
{
    static CHnmoTimetableWindow s_instance;
    return s_instance;
}

void CHnmoTimetableWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoTimetableCommand(HnmoTimetableActionType::Request, u"");
}

void CHnmoTimetableWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoTimetableWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoTimetableWindow::BindModel(Rml::DataModelConstructor& c, TimetableRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<TimetableRowItem>();
    rowStruct.RegisterMember("name", &TimetableRowItem::name);
    rowStruct.RegisterMember("time", &TimetableRowItem::time);
    rowStruct.RegisterMember("status", &TimetableRowItem::status);
    rowStruct.RegisterMember("maps", &TimetableRowItem::maps);
    rowStruct.RegisterMember("drops", &TimetableRowItem::drops);
    rowStruct.RegisterMember("active", &TimetableRowItem::active);
    c.RegisterArray<std::vector<TimetableRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("tt_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoTimetableCommand(HnmoTimetableActionType::Request, u"");
    });
    c.BindEventCallback("tt_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoTimetableWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &TimetableRmlModel::title, "title", Tx("Event Timetable", "Lịch sự kiện"));
    SyncField(b, &TimetableRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &TimetableRmlModel::emptyLabel, "empty_label", Tx("No scheduled events.", "Chưa có sự kiện."));
    SyncField(b, &TimetableRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &TimetableRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoTimetableWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();

    // "now" is the server's clock: this computer's may be wrong.
    const std::int64_t now = JsonLong(j, "now");
    std::vector<TimetableRowItem> rows;
    if (j.contains("entries") && j["entries"].is_array())
    {
        for (const auto& entry : j["entries"])
        {
            TimetableRowItem row;
            row.name = JsonBoth(entry, "name");
            row.active = JsonBool(entry, "active");
            const std::int64_t start = JsonLong(entry, "nextStart");
            const std::int64_t end = JsonLong(entry, "endsAt");
            if (start > 0)
                row.time = Tx("Next: ", "Lần tới: ") + LocalTimeOf(start);
            if (row.active)
                row.status = end > now ? Tx("Open, ", "Đang mở, còn ") + TimeLeft(end - now) + Tx(" left", "")
                                       : std::string(Tx("Open now", "Đang mở"));
            else if (start > 0)
                row.status = Tx("In ", "Còn ") + TimeLeft(start - now);
            if (const std::string maps = JsonBoth(entry, "maps"); !maps.empty())
                row.maps = Tx("Map: ", "Bản đồ: ") + maps;
            if (const std::string drops = JsonBoth(entry, "drops"); !drops.empty())
                row.drops = Tx("Drops: ", "Rơi đồ: ") + drops;
            rows.push_back(std::move(row));
        }
    }
    if (JsonBool(j, "off"))
    {
        rows.clear();
        SyncField(b, &TimetableRmlModel::emptyLabel, "empty_label",
                  Tx("The host has switched the timetable off.", "Máy chủ đang tắt lịch sự kiện."));
    }

    SyncField(b, &TimetableRmlModel::loading, "loading", false);
    SyncField(b, &TimetableRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &TimetableRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoLuckyNumberWindow& CHnmoLuckyNumberWindow::Instance()
{
    static CHnmoLuckyNumberWindow s_instance;
    return s_instance;
}

void CHnmoLuckyNumberWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoLuckyNumberCommand(HnmoLuckyNumberActionType::Request, 0);
}

void CHnmoLuckyNumberWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoLuckyNumberWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoLuckyNumberWindow::BindModel(Rml::DataModelConstructor& c, LuckyNumberRmlModel& model)
{
    c.Bind("loading", &model.loading);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("round_text", &model.roundText);
    c.Bind("pool_text", &model.poolText);
    c.Bind("my_picks_text", &model.myPicksText);
    c.Bind("pick_input", &model.pickInput);
    c.Bind("status_text", &model.statusText);
    c.Bind("buy_label", &model.buyLabel);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("close_label", &model.closeLabel);

    c.BindEventCallback("ln_buy", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
        {
            const std::uint32_t num = static_cast<std::uint32_t>(std::strtoul(m_View.Binder().GetModel().pickInput.c_str(), nullptr, 10));
            SocketClient->ToGameServer()->SendHnmoLuckyNumberCommand(HnmoLuckyNumberActionType::Pick, num);
        }
    });
    c.BindEventCallback("ln_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoLuckyNumberCommand(HnmoLuckyNumberActionType::ClaimOwed, 0);
    });
    c.BindEventCallback("ln_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoLuckyNumberWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &LuckyNumberRmlModel::title, "title", Tx("Lucky Number", "Số may mắn"));
    SyncField(b, &LuckyNumberRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &LuckyNumberRmlModel::buyLabel, "buy_label", Tx("Pick", "Chọn số"));
    SyncField(b, &LuckyNumberRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận thưởng"));
    SyncField(b, &LuckyNumberRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoLuckyNumberWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();

    SyncField(b, &LuckyNumberRmlModel::loading, "loading", false);
    SyncField(b, &LuckyNumberRmlModel::roundText, "round_text", JsonStr(j, "roundText", Tx("Active round", "Vòng hiện tại")));
    SyncField(b, &LuckyNumberRmlModel::poolText, "pool_text", JsonStr(j, "poolText"));
    SyncField(b, &LuckyNumberRmlModel::myPicksText, "my_picks_text", JsonStr(j, "myPicksText"));
    SyncField(b, &LuckyNumberRmlModel::statusText, "status_text", JsonStr(j, "message"));
    return true;
}
} // namespace mu::ui::hnmo
