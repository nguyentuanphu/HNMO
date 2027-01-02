#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup3Windows.h"

#include "Data/GameConfig/GameConfig.h"
#include "Engine/Object/ZzzCharacter.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/QoL/EventsTimetableWindow.h"
#include "UI/QoL/LiveEventsPortalFetcher.h"
#include "UI/QoL/LiveEventsWatchWindow.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <charconv>
#include <cstdio>
#include <ctime>
#include <filesystem>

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

std::string ActivePortalRealm()
{
    const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
    switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
    {
    case GameLogic::SeasonNine::RealmKey::Classic: return "classic";
    case GameLogic::SeasonNine::RealmKey::SeasonNine: return "s9";
    case GameLogic::SeasonNine::RealmKey::Arena: return "arena";
    case GameLogic::SeasonNine::RealmKey::SeasonSix:
    default: return s9State.IsClassicRealm() ? "classic" : (s9State.IsSeasonNineRealm() ? "s9" : "s6");
    }
}

std::filesystem::path EventRemindersPath()
{
    const auto configDir = GameConfig::GetInstance().GetConfigPath().parent_path();
    return configDir.empty() ? std::filesystem::path("event-reminders.json") : (configDir / "event-reminders.json");
}

void EnsureEventRemindersLoaded(UI::QoL::EventsTimetableWindow& eventsWin, std::int64_t serverNow)
{
    static bool s_remindersLoaded = false;
    if (s_remindersLoaded)
        return;
    s_remindersLoaded = true;
    const std::filesystem::path remindersPath = EventRemindersPath();
    std::error_code ec;
    if (std::filesystem::exists(remindersPath, ec))
        eventsWin.LoadRemindersFromFile(remindersPath, serverNow);
}

std::string TierName(const std::string& tier)
{
    if (tier == "top1")
        return Tx("Rank 1", "Hạng 1");
    if (tier == "top2")
        return Tx("Rank 2", "Hạng 2");
    if (tier == "top3")
        return Tx("Rank 3", "Hạng 3");
    if (tier == "top10")
        return Tx("Ranks 4 to 10", "Hạng 4 đến 10");
    if (tier == "participation")
        return Tx("Participation", "Tham gia");
    return Tx("Last hit", "Đòn cuối");
}

std::string ClassName(int characterClass)
{
    switch (characterClass)
    {
    case 0: return Tx("Dark Wizard", "Phù Thủy");
    case 1: return Tx("Dark Knight", "Chiến Binh");
    case 2: return Tx("Fairy Elf", "Tiên Nữ");
    case 3: return Tx("Magic Gladiator", "Đấu Sĩ");
    case 4: return Tx("Dark Lord", "Chúa Tể");
    case 5: return Tx("Summoner", "Thuật Sĩ");
    case 6: return Tx("Rage Fighter", "Thiết Binh");
    default: return {};
    }
}

// What a race counts.
std::string KindText(const std::string& kind, const std::string& event)
{
    if (kind == "ResetsGained")
        return Tx("Resets done", "Số lần reset");
    if (kind == "LevelsGained")
        return Tx("Levels gained", "Số cấp tăng");
    if (kind == "LevelReached")
        return Tx("Highest level reached", "Cấp cao nhất đạt được");
    if (kind == "BossHuntPoints")
        return Tx("Boss-hunt points", "Điểm săn boss");
    if (kind == "PkKills")
        return Tx("Players defeated (PK)", "Số lần hạ người chơi (PK)");
    if (kind == "GuildPoints")
        return Tx("Guild points", "Điểm bang hội");
    if (kind == "MonsterKills")
        return Tx("Monsters defeated", "Số quái bị hạ");
    if (kind == "EventWins")
    {
        if (event == "BloodCastle")
            return Tx("Blood Castle wins", "Số lần thắng Huyết Lâu");
        if (event == "DevilSquare")
            return Tx("Devil Square wins", "Số lần thắng Quảng Trường Quỷ");
        if (event == "ChaosCastle")
            return Tx("Chaos Castle wins", "Số lần thắng Hỗn Nguyên Lâu");
        return Tx("Event wins", "Số lần thắng sự kiện");
    }
    return Tx("Minutes in the game", "Số phút trong trò chơi");
}

// A value with its unit: "12 resets", "level 380".
std::string ValueText(const std::string& kind, std::int64_t value)
{
    std::string text = Tx("%s min", "%s phút");
    if (kind == "ResetsGained")
        text = Tx("%s resets", "%s lần reset");
    else if (kind == "LevelsGained")
        text = Tx("%s levels", "%s cấp");
    else if (kind == "LevelReached")
        text = Tx("level %s", "cấp %s");
    else if (kind == "BossHuntPoints" || kind == "GuildPoints")
        text = Tx("%s points", "%s điểm");
    else if (kind == "PkKills")
        text = Tx("%s players", "%s người chơi");
    else if (kind == "EventWins")
        text = Tx("%s wins", "%s lần thắng");
    else if (kind == "MonsterKills")
        text = Tx("%s monsters", "%s quái");
    return Fill(text, {Grouped(value)});
}

std::string PeriodText(const std::string& period)
{
    if (period == "Daily")
        return Tx("daily", "hằng ngày");
    if (period == "Weekly")
        return Tx("weekly", "hằng tuần");
    if (period == "Monthly")
        return Tx("monthly", "hằng tháng");
    return Tx("special dates", "ngày đặc biệt");
}

// Who takes part.
std::string ScopeText(const nlohmann::json& race)
{
    if (JsonStr(race, "kind") == "GuildPoints")
        return Tx("guilds (every member gets the prize)", "bang hội (mọi thành viên đều nhận thưởng)");
    const std::string scope = JsonStr(race, "scope");
    if (scope == "OneClass")
        return Fill(Tx("only %s", "chỉ %s"), {ClassName(JsonInt(race, "cls"))});
    if (scope == "PerClass")
        return Tx("a table per class", "mỗi lớp một bảng");
    return Tx("all classes", "mọi lớp nhân vật");
}

std::vector<HnmoLineItem> PrizeLines(const nlohmann::json& race)
{
    std::vector<HnmoLineItem> lines;
    for (const auto& prize : JsonList(race, "prizes"))
    {
        const std::string reward = RewardText(prize, true);
        if (reward.empty())
            continue;
        const int from = JsonInt(prize, "from");
        const int to = JsonInt(prize, "to");
        const std::string ranks =
            to > from ? Fill(Tx("Ranks %s-%s", "Hạng %s-%s"), {std::to_string(from), std::to_string(to)})
                      : Fill(Tx("Rank %s", "Hạng %s"), {std::to_string(from)});
        lines.push_back({ranks + ": " + reward});
    }
    if (const auto minimum = JsonLong(race, "minimum"); minimum > 1)
        lines.push_back({Fill(Tx("At least %s for a prize.", "Cần ít nhất %s để nhận thưởng."),
                              {ValueText(JsonStr(race, "kind"), minimum)})});
    return lines;
}

// What the server answered to "Take"; empty for any other state it sends.
std::string ClaimAnswer(const nlohmann::json& state)
{
    if (!state.contains("event") || JsonStr(state["event"], "type") != "claim")
        return {};
    const std::string result = JsonStr(state["event"], "result");
    if (result == "Ok")
        return Tx("Rewards received.", "Đã nhận phần thưởng.");
    if (result == "BagFull")
        return Tx("Your bag is full: make room, then take them again.", "Túi của bạn đã đầy: hãy dọn chỗ rồi nhận lại.");
    return Tx("No rewards are waiting.", "Không có phần thưởng nào đang chờ.");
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
    SyncField(b, &WorldBossesRmlModel::emptyLabel, "empty_label", Tx("No world bosses right now.", "Hiện chưa có boss thế giới nào."));
    SyncField(b, &WorldBossesRmlModel::owedHead, "owed_head",
              Tx("Rewards waiting for room in your bag", "Phần thưởng đang chờ chỗ trống trong túi"));
    SyncField(b, &WorldBossesRmlModel::claimLabel, "claim_label", Tx("Take", "Nhận"));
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
    const std::int64_t now = JsonLong(j, "now");

    std::vector<WorldBossRowItem> rows;
    for (const auto& boss : JsonList(j, "bosses"))
    {
        WorldBossRowItem row;
        row.id = JsonStr(boss, "id");
        row.name = JsonBoth(boss, "name");
        row.map = JsonStr(boss, "mapName");
        row.alive = boss.contains("alive") && boss["alive"].is_object();
        if (row.alive)
        {
            const auto& fight = boss["alive"];
            const std::int64_t leaves = JsonLong(fight, "despawnAt");
            row.status = Fill(Tx("On the map now at %s, %s: leaves in %s", "Đang ở trên bản đồ tại %s, %s: rời đi sau %s"),
                              {std::to_string(JsonInt(fight, "x")), std::to_string(JsonInt(fight, "y")),
                               TimeLeft(leaves - now)});
            row.when = LocalTimeOf(leaves);
            if (const int rank = JsonInt(fight, "myRank"); rank > 0)
                row.mine = Fill(Tx("Your damage: %s (rank %s of %s)", "Sát thương của bạn: %s (hạng %s trên %s)"),
                                {Grouped(JsonLong(fight, "myDamage")), std::to_string(rank),
                                 std::to_string(JsonInt(fight, "fighters"))});
            else
                row.mine = Tx("You haven't hit it yet.", "Bạn chưa đánh trúng boss.");
            for (const auto& line : JsonList(fight, "top"))
                row.top.push_back({std::to_string(JsonInt(line, "rank")) + ". " + JsonStr(line, "name") + " - " +
                                   Grouped(JsonLong(line, "damage"))});
        }
        else if (const std::int64_t next = JsonLong(boss, "nextSpawn"); next > 0)
        {
            row.status = Fill(Tx("Next: in %s", "Lần tới: sau %s"), {TimeLeft(next - now)});
            row.when = LocalTimeOf(next);
        }
        else
        {
            row.status = Tx("No spawn planned.", "Chưa có lịch xuất hiện.");
        }
        rows.push_back(std::move(row));
    }

    std::vector<HnmoLineItem> owed;
    for (const auto& entry : JsonList(j, "owed"))
    {
        const nlohmann::json reward = entry.contains("reward") ? entry["reward"] : nlohmann::json::object();
        owed.push_back({JsonBoth(entry, "boss") + " - " + TierName(JsonStr(entry, "tier")) + ": " +
                        RewardText(reward, !JsonBool(reward, "coinsGiven"))});
    }

    const int rank = JsonInt(j, "huntRank");
    const std::string points = Grouped(JsonLong(j, "huntPoints"));
    const std::string weekEnds = TimeLeft(JsonLong(j, "weekEnds") - now);
    SyncField(b, &WorldBossesRmlModel::pointsText, "points_text",
              Rml::String(rank > 0 ? Fill(Tx("Boss-hunt points this week: %s (rank %s). The week ends in %s.",
                                             "Điểm săn boss tuần này: %s (hạng %s). Tuần kết thúc sau %s."),
                                          {points, std::to_string(rank), weekEnds})
                                   : Fill(Tx("Boss-hunt points this week: %s. The week ends in %s.",
                                             "Điểm săn boss tuần này: %s. Tuần kết thúc sau %s."),
                                          {points, weekEnds})));
    const std::string claimed = ClaimAnswer(j);
    SyncField(b, &WorldBossesRmlModel::hintText, "hint_text",
              Rml::String(!claimed.empty() ? claimed
                                           : std::string(Tx("Rewards go by the damage you deal; no damage, no reward.",
                                                            "Phần thưởng tính theo sát thương bạn gây ra; không gây sát "
                                                            "thương thì không có thưởng."))));
    SyncField(b, &WorldBossesRmlModel::hasOwed, "has_owed", !owed.empty());
    SyncField(b, &WorldBossesRmlModel::owed, "owed", std::move(owed));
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
    SyncField(b, &TopRacesRmlModel::emptyLabel, "empty_label", Tx("No top race is running right now.", "Hiện không có cuộc đua top nào."));
    SyncField(b, &TopRacesRmlModel::upcomingHead, "upcoming_head", Tx("Coming races", "Cuộc đua sắp tới"));
    SyncField(b, &TopRacesRmlModel::historyHead, "history_head", Tx("Past winners", "Người thắng trước đây"));
    SyncField(b, &TopRacesRmlModel::owedHead, "owed_head",
              Tx("Prizes waiting for room in your bag", "Phần thưởng đang chờ túi còn chỗ"));
    SyncField(b, &TopRacesRmlModel::claimLabel, "claim_label", Tx("Take", "Nhận"));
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
    const std::int64_t now = JsonLong(j, "now");
    const nlohmann::json none = nlohmann::json::object();

    std::vector<TopRaceRowItem> rows;
    for (const auto& entry : JsonList(j, "races"))
    {
        const auto& race = entry.contains("race") ? entry["race"] : none;
        const std::string kind = JsonStr(race, "kind");
        TopRaceRowItem row;
        row.id = JsonStr(race, "id");
        row.title = JsonBoth(race, "title");
        row.about = KindText(kind, JsonStr(race, "event")) + " - " + PeriodText(JsonStr(race, "period")) + " - " +
                    ScopeText(race);
        if (const int table = JsonInt(entry, "table", -1); table >= 0 && JsonStr(race, "scope") == "PerClass")
            row.about += " (" + ClassName(table) + ")";
        const std::int64_t end = JsonLong(entry, "end");
        row.time = Fill(Tx("Ends in %s", "Kết thúc sau %s"), {TimeLeft(end - now)});
        row.when = LocalTimeOf(end);
        if (!JsonBool(entry, "eligible"))
            row.mine = kind == "GuildPoints"
                           ? std::string(Tx("Join a guild to take part.", "Hãy vào một bang hội để tham gia."))
                           : Fill(Tx("Only for %s.", "Chỉ dành cho %s."), {ClassName(JsonInt(race, "cls"))});
        else if (const int rank = JsonInt(entry, "myRank"); rank > 0)
            row.mine = Fill(Tx("Your rank: %s (%s)", "Hạng của bạn: %s (%s)"),
                            {std::to_string(rank), ValueText(kind, JsonLong(entry, "myValue"))});
        else
            row.mine = Tx("You are not ranked yet.", "Bạn chưa có hạng.");
        for (const auto& line : JsonList(entry, "top"))
            row.top.push_back({std::to_string(JsonInt(line, "rank")) + ". " + JsonStr(line, "name") + " - " +
                               ValueText(kind, JsonLong(line, "value"))});
        row.prizes = PrizeLines(race);
        rows.push_back(std::move(row));
    }

    std::vector<HnmoLineItem> upcoming;
    for (const auto& entry : JsonList(j, "upcoming"))
    {
        const auto& race = entry.contains("race") ? entry["race"] : none;
        const std::int64_t start = JsonLong(entry, "start");
        upcoming.push_back({JsonBoth(race, "title") + " - " + KindText(JsonStr(race, "kind"), JsonStr(race, "event")) +
                            " - " + Fill(Tx("starts in %s", "bắt đầu sau %s"), {TimeLeft(start - now)}) + " (" +
                            LocalTimeOf(start) + ")"});
    }

    std::vector<HnmoLineItem> history;
    for (const auto& result : JsonList(j, "history"))
    {
        std::string winners;
        for (const auto& table : JsonList(result, "tables"))
        {
            const auto& lines = JsonList(table, "lines");
            if (lines.empty())
                continue;
            const std::string characterClass = ClassName(JsonInt(table, "cls", -1));
            winners += (winners.empty() ? "" : ", ") + (characterClass.empty() ? "" : characterClass + ": ") +
                       JsonStr(lines[0], "name") + " (" +
                       ValueText(JsonStr(result, "kind"), JsonLong(lines[0], "value")) + ")";
        }
        if (winners.empty())
            winners = Tx("nobody took part", "không có ai tham gia");
        history.push_back({JsonBoth(result, "title") + " - " + LocalTimeOf(JsonLong(result, "end")) + " - " + winners});
    }

    std::vector<HnmoLineItem> owed;
    for (const auto& entry : JsonList(j, "owed"))
        owed.push_back({JsonBoth(entry, "title") + " - " +
                        Fill(Tx("Rank %s", "Hạng %s"), {std::to_string(JsonInt(entry, "rank"))}) + ": " +
                        RewardText(entry.contains("reward") ? entry["reward"] : none, false)});

    const std::string claimed = ClaimAnswer(j);
    SyncField(b, &TopRacesRmlModel::hintText, "hint_text",
              Rml::String(!claimed.empty()
                              ? claimed
                              : std::string(Tx("Prizes are paid once when a race ends: coins to your account, zen and "
                                               "items to the character.",
                                               "Phần thưởng được trả một lần khi cuộc đua kết thúc: xu vào tài khoản, "
                                               "zen và vật phẩm cho nhân vật."))));
    SyncField(b, &TopRacesRmlModel::hasUpcoming, "has_upcoming", !upcoming.empty());
    SyncField(b, &TopRacesRmlModel::upcoming, "upcoming", std::move(upcoming));
    SyncField(b, &TopRacesRmlModel::hasHistory, "has_history", !history.empty());
    SyncField(b, &TopRacesRmlModel::history, "history", std::move(history));
    SyncField(b, &TopRacesRmlModel::hasOwed, "has_owed", !owed.empty());
    SyncField(b, &TopRacesRmlModel::owed, "owed", std::move(owed));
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

void SendLiveEventsTicketRequest()
{
    if (SocketClient == nullptr)
        return;
    const auto pkt = UI::QoL::LiveEventsPortalFetcher::BuildTicketRequestPacket();
    SocketClient->Send(pkt.data(), static_cast<int32_t>(pkt.size()));
}

void CHnmoTimetableWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    auto& fetcher = UI::QoL::GlobalLiveEventsPortalFetcher();
    fetcher.SetTicketRequestSender(SendLiveEventsTicketRequest);
    fetcher.RequestAsyncFetch(ActivePortalRealm());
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

void CHnmoTimetableWindow::Tick()
{
    auto& fetcher = UI::QoL::GlobalLiveEventsPortalFetcher();
    const bool watchOpen = UI::QoL::CLiveEventsWatchWindow::Instance().IsOpen();
    if (!m_Open && !watchOpen)
        return;
    if (fetcher.ApplyPendingResult() && watchOpen)
    {
        UI::QoL::CLiveEventsWatchWindow::Instance().UpdateFromState();
    }
}

void CHnmoTimetableWindow::BindModel(Rml::DataModelConstructor& c, TimetableRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<TimetableRowItem>();
    rowStruct.RegisterMember("id", &TimetableRowItem::id);
    rowStruct.RegisterMember("name", &TimetableRowItem::name);
    rowStruct.RegisterMember("time", &TimetableRowItem::time);
    rowStruct.RegisterMember("status", &TimetableRowItem::status);
    rowStruct.RegisterMember("maps", &TimetableRowItem::maps);
    rowStruct.RegisterMember("drops", &TimetableRowItem::drops);
    rowStruct.RegisterMember("remind_label", &TimetableRowItem::remindLabel);
    rowStruct.RegisterMember("watch_room_id", &TimetableRowItem::watchRoomId);
    rowStruct.RegisterMember("watch_label", &TimetableRowItem::watchLabel);
    rowStruct.RegisterMember("next_start", &TimetableRowItem::nextStart);
    rowStruct.RegisterMember("active", &TimetableRowItem::active);
    rowStruct.RegisterMember("reminded", &TimetableRowItem::reminded);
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
        UI::QoL::GlobalLiveEventsPortalFetcher().RequestAsyncFetch(ActivePortalRealm());
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoTimetableCommand(HnmoTimetableActionType::Request, u"");
    });
    c.BindEventCallback("tt_toggle_remind", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.size() < 2)
            return;
        const std::string eventId = args[0].Get<Rml::String>();
        const std::int64_t nextStart = args[1].Get<Rml::String>().empty() ? 0 : args[1].Get<std::int64_t>();
        if (eventId.empty() || nextStart <= 0)
            return;

        auto& reminders = UI::QoL::GlobalEventsTimetableWindow();
        const std::string realmKey = [&]() -> std::string {
            const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
            switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
            {
            case GameLogic::SeasonNine::RealmKey::Classic: return "classic";
            case GameLogic::SeasonNine::RealmKey::SeasonNine: return "s9";
            case GameLogic::SeasonNine::RealmKey::Arena: return "arena";
            case GameLogic::SeasonNine::RealmKey::SeasonSix:
            default: return s9State.IsClassicRealm() ? "classic" : (s9State.IsSeasonNineRealm() ? "s9" : "s6.3");
            }
        }();
        constexpr int kLeadSteps[] = {5, 10, 15, 30};
        const std::filesystem::path remindersPath = EventRemindersPath();
        const std::int64_t serverNow = reminders.GetServerAdjustedNowSeconds(static_cast<std::int64_t>(std::time(nullptr)));
        EnsureEventRemindersLoaded(reminders, serverNow);

        int currentLead = 0;
        for (const auto& rem : reminders.Reminders())
        {
            if (rem.realmKey == realmKey && rem.eventId == eventId && rem.occurrenceUnixSeconds == nextStart && !rem.firedOnce)
            {
                currentLead = rem.offsetMinutes;
                break;
            }
        }
        int nextLead = 0;
        if (currentLead == 0)
            nextLead = kLeadSteps[0];
        else if (currentLead == 5)
            nextLead = 10;
        else if (currentLead == 10)
            nextLead = 15;
        else if (currentLead == 15)
            nextLead = 30;
        else
            nextLead = 0;

        for (const int step : kLeadSteps)
            reminders.ClearReminder(realmKey, eventId, nextStart, step);
        if (nextLead > 0)
            reminders.AddOrUpdateReminder(realmKey, eventId, nextStart, nextLead, false);
        std::error_code dirEc;
        std::filesystem::create_directories(remindersPath.parent_path(), dirEc);
        reminders.SaveRemindersToFile(remindersPath, serverNow);

        auto rows = m_View.GetModel().rows;
        for (auto& row : rows)
        {
            if (row.id == eventId && row.nextStart == nextStart)
            {
                row.reminded = nextLead > 0;
                row.remindLabel = nextLead > 0
                    ? (Tx("Remind ", "Nhắc ") + std::to_string(nextLead) + Tx("m", "p"))
                    : std::string(Tx("Remind", "Hẹn nhắc"));
            }
        }
        SyncField(m_View.Binder(), &TimetableRmlModel::rows, "rows", std::move(rows));
    });
    c.BindEventCallback("tt_watch_live", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.empty())
            return;
        const std::string roomId = args[0].Get<Rml::String>();
        if (roomId.empty())
            return;
        const std::string realm = [&]() -> std::string {
            const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
            switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
            {
            case GameLogic::SeasonNine::RealmKey::Classic: return "classic";
            case GameLogic::SeasonNine::RealmKey::SeasonNine: return "s9";
            case GameLogic::SeasonNine::RealmKey::Arena: return "arena";
            case GameLogic::SeasonNine::RealmKey::SeasonSix:
            default: return s9State.IsClassicRealm() ? "classic" : (s9State.IsSeasonNineRealm() ? "s9" : "s6");
            }
        }();
        const bool inSafeZone = (Hero != nullptr && Hero->SafeZone);
        const bool featureEnabled = UI::QoL::GlobalLiveEvents3dState().IsFeatureEnabled();
        const auto err = UI::QoL::CLiveEventsWatchWindow::Instance().Open(
            UI::QoL::LiveWatchOriginScene::InWorld, roomId, realm, inSafeZone, featureEnabled);
        if (err != UI::QoL::LiveEventError::None)
            return;
        auto& fetcher = UI::QoL::GlobalLiveEventsPortalFetcher();
        fetcher.SetTicketRequestSender(SendLiveEventsTicketRequest);
        if (SocketClient != nullptr && !fetcher.HasSessionCookie() && !fetcher.IsWaitingForTicket())
        {
            fetcher.BeginTicketRequest();
            SendLiveEventsTicketRequest();
        }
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
    const std::string realmKey = [&]() -> std::string {
        const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
        switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
        {
        case GameLogic::SeasonNine::RealmKey::Classic: return "classic";
        case GameLogic::SeasonNine::RealmKey::SeasonNine: return "s9";
        case GameLogic::SeasonNine::RealmKey::Arena: return "arena";
        case GameLogic::SeasonNine::RealmKey::SeasonSix:
        default: return s9State.IsClassicRealm() ? "classic" : (s9State.IsSeasonNineRealm() ? "s9" : "s6.3");
        }
    }();
    auto formatIsoUtc = [](std::int64_t unixSec) -> std::string {
        std::time_t tt = static_cast<std::time_t>(unixSec);
        std::tm utc{};
#ifdef _WIN32
        gmtime_s(&utc, &tt);
#else
        gmtime_r(&tt, &utc);
#endif
        char buf[32]{};
        std::snprintf(buf, sizeof(buf), "%04d-%02d-%02dT%02d:%02d:%02dZ",
                      utc.tm_year + 1900, utc.tm_mon + 1, utc.tm_mday,
                      utc.tm_hour, utc.tm_min, utc.tm_sec);
        return std::string(buf);
    };
    auto& eventsWin = UI::QoL::GlobalEventsTimetableWindow();
    EnsureEventRemindersLoaded(eventsWin, now);

    nlohmann::json normalized{
        {"schemaVersion", 1},
        {"realmKey", realmKey},
        {"scheduleRevision", now},
        {"serverNowUtc", formatIsoUtc(now)},
        {"events", nlohmann::json::array()},
    };
    UI::QoL::GlobalLiveEventsPortalFetcher().ApplyPendingResult();
    std::vector<TimetableRowItem> rows;
    if (j.contains("entries") && j["entries"].is_array())
    {
        for (const auto& entry : j["entries"])
        {
            TimetableRowItem row;
            row.id = JsonStr(entry, "id");
            row.name = JsonBoth(entry, "name");
            row.active = JsonBool(entry, "active");
            const std::int64_t start = JsonLong(entry, "nextStart");
            const std::int64_t end = JsonLong(entry, "endsAt");
            row.nextStart = start;
            if (start > 0)
            {
                std::string nameEn = row.name;
                std::string nameVi = row.name;
                if (entry.contains("name") && entry["name"].is_object())
                {
                    if (entry["name"].contains("en") && entry["name"]["en"].is_string())
                        nameEn = entry["name"]["en"].get<std::string>();
                    if (entry["name"].contains("vi") && entry["name"]["vi"].is_string())
                        nameVi = entry["name"]["vi"].get<std::string>();
                }
                normalized["events"].push_back({
                    {"eventId", row.id},
                    {"mapId", static_cast<int>(JsonLong(entry, "mapId"))},
                    {"title", {{"en", nameEn}, {"vi", nameVi}}},
                    {"nextStartUtc", formatIsoUtc(start)},
                    {"status", row.active ? "open_now" : "upcoming"},
                });
                row.time = Tx("Next: ", "Lần tới: ") + LocalTimeOf(start);
                int matchedLead = 0;
                for (const auto& rem : eventsWin.Reminders())
                {
                    if (rem.realmKey == realmKey && rem.eventId == row.id && rem.occurrenceUnixSeconds == start && !rem.firedOnce)
                    {
                        matchedLead = rem.offsetMinutes;
                        break;
                    }
                }
                row.reminded = matchedLead > 0;
                row.remindLabel = matchedLead > 0
                    ? (Tx("Remind ", "Nhắc ") + std::to_string(matchedLead) + Tx("m", "p"))
                    : std::string(Tx("Remind", "Hẹn nhắc"));
            }
            if (row.active)
                row.status = end > now ? Tx("Open, ", "Đang mở, còn ") + TimeLeft(end - now) + Tx(" left", "")
                                       : std::string(Tx("Open now", "Đang mở"));
            else if (start > 0)
                row.status = Tx("In ", "Còn ") + TimeLeft(start - now);
            if (const std::string maps = JsonBoth(entry, "maps"); !maps.empty())
                row.maps = Tx("Map: ", "Bản đồ: ") + maps;
            if (const std::string drops = JsonBoth(entry, "drops"); !drops.empty())
                row.drops = Tx("Drops: ", "Rơi đồ: ") + drops;
            // Main #8310253763: until the game-server ticket + WebSocket stream +
            // isolated scene picture work end-to-end, keep "Watch live" hidden so
            // players never wait forever.
            constexpr bool kLiveEventsStreamReady = false;
            if (kLiveEventsStreamReady && UI::QoL::GlobalLiveEvents3dState().IsFeatureEnabled())
            {
                const std::string eventKind = JsonStr(entry, "eventType", row.id);
                int eventLevel = 0;
                if (entry.contains("gameLevel") && entry["gameLevel"].is_number_integer())
                    eventLevel = entry["gameLevel"].get<int>();
                else if (entry.contains("level") && entry["level"].is_number_integer())
                    eventLevel = entry["level"].get<int>();
                std::optional<int> serverId;
                if (entry.contains("serverId") && entry["serverId"].is_number_integer())
                    serverId = entry["serverId"].get<int>();
                if (const auto* match = UI::QoL::GlobalLiveEvents3dState().MatchRoom(eventKind, eventLevel, serverId))
                {
                    row.watchRoomId = match->roomId;
                    row.watchLabel = Tx("Watch live", "Xem tr\u1EF1c ti\u1EBFp");
                }
            }
            rows.push_back(std::move(row));
        }
    }
    if (JsonBool(j, "off"))
    {
        rows.clear();
        SyncField(b, &TimetableRmlModel::emptyLabel, "empty_label",
                  Tx("The host has switched the timetable off.", "Server đang tắt lịch sự kiện."));
    }

    if (!normalized["events"].empty() && !JsonBool(j, "off"))
    {
        const std::int64_t clientNow = static_cast<std::int64_t>(std::time(nullptr));
        eventsWin.LoadTimetableJson(normalized.dump(), clientNow, realmKey);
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
    RegisterLineItem(c);
    c.Bind("loading", &model.loading);
    c.Bind("is_off", &model.isOff);
    c.Bind("can_pick", &model.canPick);
    c.Bind("has_owed", &model.hasOwed);
    c.Bind("has_draws", &model.hasDraws);
    c.Bind("off_label", &model.offLabel);
    c.Bind("owed_head", &model.owedHead);
    c.Bind("draws_head", &model.drawsHead);
    c.Bind("prizes", &model.prizes);
    c.Bind("owed", &model.owed);
    c.Bind("draws", &model.draws);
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
        auto& binder = m_View.Binder();
        const int number = PickOf(binder.GetModel().pickInput, m_Lowest, m_Highest);
        if (number < 0)
        {
            SyncField(binder, &LuckyNumberRmlModel::statusText, "status_text",
                      Rml::String(Fill(Tx("Type a number from %s to %s.", "Hãy nhập một số từ %s đến %s."),
                                       {std::to_string(m_Lowest), std::to_string(m_Highest)})));
            return;
        }
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoLuckyNumberCommand(HnmoLuckyNumberActionType::Pick,
                                                                     static_cast<std::uint32_t>(number));
    });
    c.BindEventCallback("ln_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoLuckyNumberCommand(HnmoLuckyNumberActionType::ClaimOwed, 0);
    });
    c.BindEventCallback("ln_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

int CHnmoLuckyNumberWindow::PickOf(const std::string& typed, int lowest, int highest)
{
    int number = 0;
    const char* end = typed.data() + typed.size();
    const auto [read, error] = std::from_chars(typed.data(), end, number);
    return error == std::errc{} && read == end && number >= lowest && number <= highest && number >= 0 ? number : -1;
}

void CHnmoLuckyNumberWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &LuckyNumberRmlModel::offLabel, "off_label",
              Tx("The host has switched the lucky number off.", "Server đang tắt con số may mắn."));
    SyncField(b, &LuckyNumberRmlModel::owedHead, "owed_head",
              Tx("Jewels waiting for room in your bag", "Ngọc đang chờ chỗ trống trong túi"));
    SyncField(b, &LuckyNumberRmlModel::drawsHead, "draws_head", Tx("Recent draws", "Kết quả quay gần đây"));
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

    const std::int64_t now = JsonLong(j, "now");
    const nlohmann::json none = nlohmann::json::object();
    const auto field = [&none](const nlohmann::json& of, const char* key) -> const nlohmann::json& {
        return of.contains(key) && of[key].is_object() ? of[key] : none;
    };
    m_Lowest = JsonInt(j, "minNumber", 0);
    m_Highest = JsonInt(j, "maxNumber", -1);
    const bool off = !JsonBool(j, "enabled");

    const auto prizeText = [](const nlohmann::json& prize) {
        std::string text;
        if (const auto coins = JsonLong(prize, "coins"); coins > 0 && ShowsCoins())
            text = Grouped(coins) + " " + CoinName(JsonStr(prize, "coinType"));
        if (const int jewels = JsonInt(prize, "jewelCount"); jewels > 0)
            text += (text.empty() ? "" : " + ") + JsonStr(prize, "jewelName") + " x" + std::to_string(jewels);
        return text;
    };
    const auto& prizes = field(j, "prizes");
    // A prize of coins only is none in a season without a cash shop.
    std::vector<HnmoLineItem> prizeLines;
    if (const std::string prize = prizeText(field(prizes, "exact")); !prize.empty())
        prizeLines.push_back({Tx("The whole number: ", "Trúng cả số: ") + prize});
    if (const auto& lastDigit = field(prizes, "lastDigit"); JsonBool(lastDigit, "enabled"))
    {
        if (const std::string prize = prizeText(lastDigit); !prize.empty())
            prizeLines.push_back({Tx("The last digit: ", "Trúng số cuối: ") + prize});
    }

    const auto& picks = JsonList(j, "myPicks");
    const int mostPicks = JsonInt(j, "maxPicksPerDay");
    std::string mine = Fill(Tx("Your picks (%s of %s)", "Số bạn đã chọn (%s trên %s)"),
                            {std::to_string(picks.size()), std::to_string(mostPicks)});
    for (std::size_t i = 0; i < picks.size(); ++i)
        mine += (i == 0 ? ": " : ", ") + std::to_string(JsonInt(picks[i], "number"));

    std::vector<HnmoLineItem> owed;
    for (const auto& entry : JsonList(j, "owed"))
        owed.push_back({JsonStr(entry, "name") + " x" + std::to_string(JsonInt(entry, "count")) + " (" +
                        JsonStr(entry, "dateKey") + ")"});

    std::vector<HnmoLineItem> draws;
    for (const auto& draw : JsonList(j, "recentDraws"))
    {
        std::string winners;
        for (const auto& winner : JsonList(draw, "winners"))
            winners += (winners.empty() ? "" : ", ") + JsonStr(winner, "name");
        if (winners.empty())
            winners = Tx("no winners", "chưa có người trúng");
        draws.push_back({JsonStr(draw, "dateKey") + ": " + std::to_string(JsonInt(draw, "winningNumber")) + " - " +
                         winners});
        if (draws.size() == 5)
            break;
    }

    const std::int64_t drawAt = JsonLong(j, "nextDrawAt");
    SyncField(b, &LuckyNumberRmlModel::loading, "loading", false);
    SyncField(b, &LuckyNumberRmlModel::isOff, "is_off", off);
    SyncField(b, &LuckyNumberRmlModel::canPick, "can_pick",
              !off && m_Highest >= m_Lowest && static_cast<int>(picks.size()) < mostPicks);
    SyncField(b, &LuckyNumberRmlModel::roundText, "round_text",
              Rml::String(Fill(Tx("Next draw in %s (%s)", "Lần quay tới sau %s (%s)"),
                               {TimeLeft(drawAt - now), LocalTimeOf(drawAt)})));
    std::string pool = Fill(Tx("Numbers %s to %s.", "Các số từ %s đến %s."),
                            {std::to_string(m_Lowest), std::to_string(m_Highest)});
    if (const auto zen = JsonLong(j, "entryCostZen"); zen > 0)
        pool += Fill(Tx(" A pick costs %s Zen.", " Mỗi lần chọn tốn %s Zen."), {Grouped(zen)});
    SyncField(b, &LuckyNumberRmlModel::poolText, "pool_text", Rml::String(pool));
    SyncField(b, &LuckyNumberRmlModel::myPicksText, "my_picks_text", Rml::String(mine));
    SyncField(b, &LuckyNumberRmlModel::statusText, "status_text", Rml::String(JsonBoth(field(j, "event"), "text")));
    SyncField(b, &LuckyNumberRmlModel::prizes, "prizes", std::move(prizeLines));
    SyncField(b, &LuckyNumberRmlModel::hasOwed, "has_owed", !owed.empty());
    SyncField(b, &LuckyNumberRmlModel::owed, "owed", std::move(owed));
    SyncField(b, &LuckyNumberRmlModel::hasDraws, "has_draws", !draws.empty());
    SyncField(b, &LuckyNumberRmlModel::draws, "draws", std::move(draws));
    return true;
}
} // namespace mu::ui::hnmo
