#include "stdafx.h"
#include "UI/Hnmo/HnmoRankingWindow.h"

#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "Network/Server/WSclient.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <utility>

namespace mu::ui::hnmo
{
namespace
{
// The server names an event by its type (MiniGameType.cs).
std::string EventName(const std::string& type)
{
    if (type == "BloodCastle")
        return Tx("Blood Castle", "Huyết Lâu");
    if (type == "DevilSquare")
        return Tx("Devil Square", "Quảng Trường Quỷ");
    if (type == "ChaosCastle")
        return Tx("Chaos Castle", "Hỗn Nguyên Lâu");
    if (type == "IllusionTemple")
        return Tx("Illusion Temple", "Đền Ảo Ảnh");
    if (type == "Kanturu")
        return Tx("Kanturu", "Lãnh địa Kanturu");
    if (type == "ImperialGuardian")
        return "Imperial Guardian";
    return type;
}

// Level, and the master level behind it where the season has one: "400 +50".
std::string LevelText(const nlohmann::json& entry)
{
    const std::int64_t master = JsonLong(entry, "masterLevel");
    const std::string level = std::to_string(JsonLong(entry, "level"));
    return master > 0 && !GameLogic::SeasonNine::ClientState().IsClassicRealm() ? level + " +" + std::to_string(master)
                                                                               : level;
}

std::string OrDash(std::string text)
{
    return text.empty() ? "-" : std::move(text);
}

RankingRowItem Row(const nlohmann::json& entry, const std::string& myName)
{
    RankingRowItem row;
    row.rank = std::to_string(JsonLong(entry, "rank"));
    row.name = JsonStr(entry, "name");
    row.className = OrDash(JsonStr(entry, "className"));
    row.isMine = !myName.empty() && row.name == myName;
    return row;
}
} // namespace

CHnmoRankingWindow& CHnmoRankingWindow::Instance()
{
    static CHnmoRankingWindow s_instance;
    return s_instance;
}

void CHnmoRankingWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    Refresh();
}

void CHnmoRankingWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoRankingWindow::Refresh()
{
    if (m_RequestSenderForTesting)
        m_RequestSenderForTesting();
    else if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoRankingCommand(0, u"");
}

void CHnmoRankingWindow::SelectTab(int tab)
{
    if (tab < Characters || tab > Events)
        return;
    m_Tab = tab;
    ShowAnswer();
}

void CHnmoRankingWindow::BindModel(Rml::DataModelConstructor& c, RankingRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<RankingRowItem>();
    rowStruct.RegisterMember("is_head", &RankingRowItem::isHead);
    rowStruct.RegisterMember("is_mine", &RankingRowItem::isMine);
    rowStruct.RegisterMember("rank", &RankingRowItem::rank);
    rowStruct.RegisterMember("name", &RankingRowItem::name);
    rowStruct.RegisterMember("class_name", &RankingRowItem::className);
    rowStruct.RegisterMember("first", &RankingRowItem::first);
    rowStruct.RegisterMember("second", &RankingRowItem::second);
    rowStruct.RegisterMember("third", &RankingRowItem::third);
    c.RegisterArray<std::vector<RankingRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_off", &model.isOff);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("has_online", &model.hasOnline);
    c.Bind("has_guilds", &model.hasGuilds);
    c.Bind("has_events", &model.hasEvents);
    c.Bind("has_class", &model.hasClass);
    c.Bind("has_third", &model.hasThird);
    c.Bind("tab", &model.tab);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("off_label", &model.offLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("mine_text", &model.mineText);
    c.Bind("updated_text", &model.updatedText);
    c.Bind("characters_tab", &model.charactersTab);
    c.Bind("online_tab", &model.onlineTab);
    c.Bind("guilds_tab", &model.guildsTab);
    c.Bind("events_tab", &model.eventsTab);
    c.Bind("name_head", &model.nameHead);
    c.Bind("class_head", &model.classHead);
    c.Bind("first_head", &model.firstHead);
    c.Bind("second_head", &model.secondHead);
    c.Bind("third_head", &model.thirdHead);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("rk_tab", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.size() == 1)
            SelectTab(args[0].Get<int>(-1));
    });
    c.BindEventCallback("rk_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Refresh(); });
    c.BindEventCallback("rk_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoRankingWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &RankingRmlModel::title, "title", Tx("Rankings", "Bảng xếp hạng"));
    SyncField(b, &RankingRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &RankingRmlModel::offLabel, "off_label", Tx("The rankings are off on this server.", "Bảng xếp hạng đang tắt trên máy chủ này."));
    SyncField(b, &RankingRmlModel::charactersTab, "characters_tab", Tx("Characters", "Nhân vật"));
    SyncField(b, &RankingRmlModel::onlineTab, "online_tab", Tx("Online", "Trực tuyến"));
    SyncField(b, &RankingRmlModel::guildsTab, "guilds_tab", Tx("Guilds", "Bang hội"));
    SyncField(b, &RankingRmlModel::eventsTab, "events_tab", Tx("Events", "Sự kiện"));
    SyncField(b, &RankingRmlModel::classHead, "class_head", Tx("Class", "Lớp"));
    SyncField(b, &RankingRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &RankingRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoRankingWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_Answer = std::move(j);
    m_View.Ensure();
    RefreshLabels();
    ShowAnswer();
    return true;
}

void CHnmoRankingWindow::ShowAnswer()
{
    if (!m_Answer.is_object())
        return; // nothing came yet
    const auto& j = m_Answer;
    const bool showOnline = JsonBool(j, "showOnline");
    const bool showGuilds = JsonBool(j, "showGuilds");
    const bool showEvents = JsonBool(j, "showEvents");
    if ((m_Tab == Online && !showOnline) || (m_Tab == Guilds && !showGuilds) || (m_Tab == Events && !showEvents))
        m_Tab = Characters;

    const auto& mine = j.contains("myRank") ? j["myRank"] : j;
    const std::string myName = JsonStr(mine, "name");
    std::vector<RankingRowItem> rows;
    Rml::String nameHead = Tx("Character", "Nhân vật");
    Rml::String firstHead = Tx("Resets", "Reset");
    Rml::String secondHead = Tx("Level", "Cấp");
    Rml::String thirdHead;
    Rml::String empty;
    switch (m_Tab)
    {
    case Online:
        thirdHead = Tx("Map", "Bản đồ");
        empty = Tx("No players online.", "Chưa có người chơi nào trực tuyến.");
        for (const auto& entry : JsonList(j, "online"))
        {
            RankingRowItem row = Row(entry, myName);
            row.first = std::to_string(JsonLong(entry, "resets"));
            row.second = LevelText(entry);
            row.third = OrDash(JsonStr(entry, "mapName"));
            rows.push_back(std::move(row));
        }
        break;
    case Guilds:
        nameHead = Tx("Guild", "Bang hội");
        firstHead = Tx("Score", "Điểm");
        secondHead = Tx("Members", "Thành viên");
        thirdHead = Tx("Hostile to", "Đối địch");
        empty = Tx("No guilds yet.", "Chưa có bang hội nào.");
        for (const auto& entry : JsonList(j, "guilds"))
        {
            RankingRowItem row = Row(entry, {});
            row.first = Grouped(JsonLong(entry, "score"));
            row.second = std::to_string(JsonLong(entry, "memberCount"));
            row.third = OrDash(JsonStr(entry, "alliance")); // the server's name of the field; it holds the hostile guild
            rows.push_back(std::move(row));
        }
        break;
    case Events:
        firstHead = Tx("Score", "Điểm");
        secondHead = Tx("Runs", "Số lượt");
        empty = Tx("No event was played yet.", "Chưa có lượt chơi sự kiện nào.");
        for (const auto& board : JsonList(j, "events"))
        {
            const auto& entries = JsonList(board, "entries");
            if (entries.empty())
                continue;
            RankingRowItem head;
            head.isHead = true;
            head.name = EventName(JsonStr(board, "eventType"));
            rows.push_back(std::move(head));
            for (const auto& entry : entries)
            {
                RankingRowItem row = Row(entry, myName);
                row.first = Grouped(JsonLong(entry, "totalScore"));
                row.second = std::to_string(JsonLong(entry, "gameCount"));
                rows.push_back(std::move(row));
            }
        }
        break;
    default:
        thirdHead = Tx("Now", "Hiện tại");
        empty = Tx("No characters yet.", "Chưa có nhân vật nào.");
        for (const auto& entry : JsonList(j, "characters"))
        {
            RankingRowItem row = Row(entry, myName);
            row.first = std::to_string(JsonLong(entry, "resets"));
            row.second = LevelText(entry);
            row.third = JsonBool(entry, "online") ? Tx("Online", "Trực tuyến") : Rml::String("-");
            rows.push_back(std::move(row));
        }
        break;
    }

    std::string own;
    if (!myName.empty())
    {
        const std::int64_t rank = JsonLong(mine, "rank");
        own = rank > 0 ? Fill(Tx("%s: number %s", "%s: hạng %s"), {myName, std::to_string(rank)})
                       : Fill(Tx("%s: not in the top %s", "%s: chưa vào top %s"), {myName, std::to_string(JsonLong(j, "topCount"))});
        own += Fill(Tx(", %s resets, level %s", ", %s reset, cấp %s"), {std::to_string(JsonLong(mine, "resets")), LevelText(mine)});
    }

    auto& b = m_View.Binder();
    SyncField(b, &RankingRmlModel::loading, "loading", false);
    SyncField(b, &RankingRmlModel::isOff, "is_off", !JsonBool(j, "enableRankings"));
    SyncField(b, &RankingRmlModel::hasOnline, "has_online", showOnline);
    SyncField(b, &RankingRmlModel::hasGuilds, "has_guilds", showGuilds);
    SyncField(b, &RankingRmlModel::hasEvents, "has_events", showEvents);
    SyncField(b, &RankingRmlModel::hasClass, "has_class", m_Tab != Guilds);
    SyncField(b, &RankingRmlModel::hasThird, "has_third", m_Tab != Events);
    SyncField(b, &RankingRmlModel::tab, "tab", int(m_Tab));
    SyncField(b, &RankingRmlModel::nameHead, "name_head", std::move(nameHead));
    SyncField(b, &RankingRmlModel::firstHead, "first_head", std::move(firstHead));
    SyncField(b, &RankingRmlModel::secondHead, "second_head", std::move(secondHead));
    SyncField(b, &RankingRmlModel::thirdHead, "third_head", std::move(thirdHead));
    SyncField(b, &RankingRmlModel::emptyLabel, "empty_label", std::move(empty));
    SyncField(b, &RankingRmlModel::mineText, "mine_text", Rml::String(own));
    SyncField(b, &RankingRmlModel::updatedText, "updated_text",
              Rml::String(Tx("As of ", "Cập nhật ") + LocalTimeOfText(JsonStr(j, "updatedAtUtc"))));
    SyncField(b, &RankingRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &RankingRmlModel::rows, "rows", std::move(rows));
}
} // namespace mu::ui::hnmo
