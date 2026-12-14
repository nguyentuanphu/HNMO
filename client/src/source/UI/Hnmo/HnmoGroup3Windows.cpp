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
    SyncField(b, &WorldBossesRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Dang tai..."));
    SyncField(b, &WorldBossesRmlModel::emptyLabel, "empty_label", Tx("No world bosses active.", "Chua co boss."));
    SyncField(b, &WorldBossesRmlModel::owedHead, "owed_head", Tx("Pending rewards", "Phan thuong cho nhan"));
    SyncField(b, &WorldBossesRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhan"));
    SyncField(b, &WorldBossesRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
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
            row.status = row.alive ? Tx("Alive", "Dang song") : Tx("Waiting", "Cho xuat hien");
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
    SyncField(b, &TopRacesRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Dang tai..."));
    SyncField(b, &TopRacesRmlModel::emptyLabel, "empty_label", Tx("No active races.", "Chua co dua top."));
    SyncField(b, &TopRacesRmlModel::upcomingHead, "upcoming_head", Tx("Upcoming", "Sap dien ra"));
    SyncField(b, &TopRacesRmlModel::historyHead, "history_head", Tx("History", "Lich su"));
    SyncField(b, &TopRacesRmlModel::owedHead, "owed_head", Tx("Pending prizes", "Phan thuong cho nhan"));
    SyncField(b, &TopRacesRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhan"));
    SyncField(b, &TopRacesRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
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
    SyncField(b, &TimetableRmlModel::title, "title", Tx("Event Timetable", "Lich su kien"));
    SyncField(b, &TimetableRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Dang tai..."));
    SyncField(b, &TimetableRmlModel::emptyLabel, "empty_label", Tx("No scheduled events.", "Chua co su kien."));
    SyncField(b, &TimetableRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Lam moi"));
    SyncField(b, &TimetableRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
}

bool CHnmoTimetableWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();

    std::vector<TimetableRowItem> rows;
    if (j.contains("events") && j["events"].is_array())
    {
        for (const auto& ev : j["events"])
        {
            TimetableRowItem row;
            row.name = JsonStr(ev, vi ? "nameVi" : "nameEn", JsonStr(ev, "nameEn"));
            row.time = JsonStr(ev, "nextTimeText", JsonStr(ev, "scheduleText"));
            row.status = JsonBool(ev, "openNow", false) ? Tx("Open now", "Dang mo") : Tx("Scheduled", "Theo lich");
            rows.push_back(std::move(row));
        }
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
    SyncField(b, &LuckyNumberRmlModel::title, "title", Tx("Lucky Number", "So may man"));
    SyncField(b, &LuckyNumberRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Dang tai..."));
    SyncField(b, &LuckyNumberRmlModel::buyLabel, "buy_label", Tx("Pick", "Chon so"));
    SyncField(b, &LuckyNumberRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhan thuong"));
    SyncField(b, &LuckyNumberRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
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
    SyncField(b, &LuckyNumberRmlModel::roundText, "round_text", JsonStr(j, "roundText", Tx("Active round", "Vong hien tai")));
    SyncField(b, &LuckyNumberRmlModel::poolText, "pool_text", JsonStr(j, "poolText"));
    SyncField(b, &LuckyNumberRmlModel::myPicksText, "my_picks_text", JsonStr(j, "myPicksText"));
    SyncField(b, &LuckyNumberRmlModel::statusText, "status_text", JsonStr(j, "message"));
    return true;
}
} // namespace mu::ui::hnmo
