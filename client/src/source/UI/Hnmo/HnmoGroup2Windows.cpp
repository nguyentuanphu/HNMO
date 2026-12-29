#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup2Windows.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/Hnmo/HnmoWindowList.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "World/MapInfra/MapManager.h"

#include <algorithm>

namespace mu::ui::hnmo
{
namespace
{
const nlohmann::json& Part(const nlohmann::json& of, const char* key)
{
    static const nlohmann::json none = nlohmann::json::object();
    return of.is_object() && of.contains(key) && of[key].is_object() ? of[key] : none;
}

std::string Percent(std::int64_t value, std::int64_t target)
{
    return std::to_string(std::clamp<std::int64_t>(value * 100 / std::max<std::int64_t>(1, target), 0, 100)) + "%";
}

// Where a step of the guide leads.
std::string WhereText(const nlohmann::json& where)
{
    if (where.empty())
        return {};
    const std::string map = StringUtils::WideToNarrow(gMapManager.GetMapName(JsonInt(where, "map")));
    const int x = JsonInt(where, "x", -1);
    if (x < 0)
        return Fill(Tx("Go to %s.", "Hãy tới %s."), {map});
    const std::string name = JsonStr(where, "name");
    return Fill("%s%s (%s, %s).", {name.empty() ? name : name + ": ", map, std::to_string(x),
                                    std::to_string(JsonInt(where, "y"))});
}

// The server's answer to a button of the missions window; empty for any other state it sends.
std::string MissionAnswer(const nlohmann::json& board)
{
    const auto& event = Part(board, "event");
    const std::string type = JsonStr(event, "type");
    const std::string result = JsonStr(event, "result");
    if (type == "claim" || type == "streak")
    {
        if (result == "Ok")
            return Tx("Reward received.", "Đã nhận thưởng.");
        if (result == "BagFull")
            return Tx("Your bag is full: make room, then claim it again. It stays claimable.",
                      "Túi đồ đã đầy: hãy dọn chỗ rồi nhận lại. Phần thưởng vẫn được giữ.");
        if (result == "ZenFull")
            return Tx("You can't carry more Zen: claim it again later. It stays claimable.",
                      "Bạn không thể mang thêm Zen: hãy nhận lại sau. Phần thưởng vẫn được giữ.");
        if (result == "AlreadyClaimed")
            return Tx("You already claimed this reward.", "Bạn đã nhận phần thưởng này rồi.");
        if (result == "NotFinished")
            return Tx("This mission isn't finished yet.", "Nhiệm vụ này chưa hoàn thành.");
    }
    if (type == "calendar")
    {
        if (result == "Ok" && JsonStr(event, "text") == "capped")
            return Tx("Today is claimed; its coins come tomorrow (today's cap is reached).",
                      "Đã nhận hôm nay; xu sẽ được cộng vào ngày mai (đã đạt giới hạn hôm nay).");
        if (result == "Ok")
            return Tx("Today's login reward received.", "Đã nhận thưởng đăng nhập hôm nay.");
        if (result == "AlreadyClaimed")
            return Tx("You already claimed today's login reward.", "Bạn đã nhận thưởng đăng nhập hôm nay rồi.");
    }
    if (type == "invite")
    {
        if (result == "Ok")
            return Tx("Invite saved. Your friend gets the coins when one of your characters reaches the level.",
                      "Đã lưu lời mời. Bạn bè của bạn nhận xu khi một nhân vật của bạn đạt cấp yêu cầu.");
        if (result == "Self")
            return Tx("You can't invite yourself.", "Bạn không thể tự mời chính mình.");
        if (result == "AlreadyInvited")
            return Tx("You already entered who invited you.", "Bạn đã nhập người mời mình rồi.");
        if (result == "SameAddress")
            return Tx("Invites from the same network don't count.", "Lời mời từ cùng một mạng không được tính.");
        if (result == "TooLate")
            return Tx("Your account is already past the invite level.", "Tài khoản của bạn đã vượt quá cấp mời.");
        if (result == "Disabled")
            return Tx("Invites are off.", "Chức năng mời đang tắt.");
        return Tx("No account has that invite code or character name.",
                  "Không có tài khoản nào có mã mời hoặc tên nhân vật đó.");
    }
    return {};
}
} // namespace

CHnmoOnboardingWindow& CHnmoOnboardingWindow::Instance()
{
    static CHnmoOnboardingWindow s_instance;
    return s_instance;
}

void CHnmoOnboardingWindow::Open()
{
    m_Open = true;
    m_SkipAsked = false;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoOnboardingRequest();
}

void CHnmoOnboardingWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoOnboardingWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoOnboardingWindow::BindModel(Rml::DataModelConstructor& c, OnboardingRmlModel& model)
{
    auto owedStruct = c.RegisterStruct<OnboardingOwedItem>();
    owedStruct.RegisterMember("line", &OnboardingOwedItem::line);
    c.RegisterArray<std::vector<OnboardingOwedItem>>();

    auto stepStruct = c.RegisterStruct<OnboardingStepItem>();
    stepStruct.RegisterMember("id", &OnboardingStepItem::id);
    stepStruct.RegisterMember("line", &OnboardingStepItem::line);
    stepStruct.RegisterMember("done", &OnboardingStepItem::done);
    stepStruct.RegisterMember("current", &OnboardingStepItem::current);
    c.RegisterArray<std::vector<OnboardingStepItem>>();

    c.Bind("positioned", &model.positioned);
    c.Bind("root_x", &model.rootX);
    c.Bind("root_y", &model.rootY);
    c.Bind("title", &model.title);
    c.Bind("loading", &model.loading);
    c.Bind("running", &model.running);
    c.Bind("has_owed", &model.hasOwed);
    c.Bind("has_steps", &model.hasSteps);
    c.Bind("can_skip_step", &model.canSkipStep);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("step_head", &model.stepHead);
    c.Bind("step_title", &model.stepTitle);
    c.Bind("step_hint", &model.stepHint);
    c.Bind("where_text", &model.whereText);
    c.Bind("count_text", &model.countText);
    c.Bind("reward_text", &model.rewardText);
    c.Bind("status_text", &model.statusText);
    c.Bind("owed_head", &model.owedHead);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("steps_head", &model.stepsHead);
    c.Bind("final_text", &model.finalText);
    c.Bind("skip_step_label", &model.skipStepLabel);
    c.Bind("skip_label", &model.skipLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("width", &model.progressWidth);
    c.Bind("owed", &model.owed);
    c.Bind("steps", &model.steps);

    c.BindEventCallback("ob_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoOnboardingAction(HnmoOnboardingActionType::ClaimRewards, u"");
    });
    c.BindEventCallback("ob_skip_step", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoOnboardingAction(HnmoOnboardingActionType::SkipStep, u"");
    });
    c.BindEventCallback("ob_skip", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (!m_SkipAsked)
        {
            m_SkipAsked = true;
            SyncField(m_View.Binder(), &OnboardingRmlModel::skipLabel, "skip_label",
                      Tx("Really skip it?", "Bỏ thật chứ?"));
            return;
        }
        m_SkipAsked = false;
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoOnboardingAction(HnmoOnboardingActionType::SkipGuide, u"");
    });
    c.BindEventCallback("ob_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoOnboardingWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &OnboardingRmlModel::title, "title", Tx("New-player guide", "Hướng dẫn tân thủ"));
    SyncField(b, &OnboardingRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &OnboardingRmlModel::owedHead, "owed_head",
              Tx("Rewards waiting for room in your bag", "Phần thưởng đang chờ chỗ trống trong túi"));
    SyncField(b, &OnboardingRmlModel::claimLabel, "claim_label", Tx("Take", "Nhận"));
    SyncField(b, &OnboardingRmlModel::stepsHead, "steps_head", Tx("All steps", "Tất cả các bước"));
    SyncField(b, &OnboardingRmlModel::skipStepLabel, "skip_step_label", Tx("Skip step", "Bỏ bước"));
    SyncField(b, &OnboardingRmlModel::skipLabel, "skip_label", Tx("Skip guide", "Bỏ qua"));
    SyncField(b, &OnboardingRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoOnboardingWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;

    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    m_SkipAsked = false;

    const std::string status = JsonStr(j, "status");
    const auto& current = Part(j, "current");
    const std::string currentId = status == "active" ? JsonStr(current, "id") : std::string{};
    const nlohmann::json none = nlohmann::json::object();
    const nlohmann::json* step = &none;
    std::vector<OnboardingStepItem> steps;
    const bool showSteps = status == "active" || status == "done" || status == "skipped";
    for (const auto& s : JsonList(j, "steps"))
    {
        OnboardingStepItem item;
        item.id = JsonStr(s, "id");
        item.done = JsonBool(s, "done");
        item.current = !currentId.empty() && item.id == currentId;
        if (item.current)
            step = &s;
        item.line = JsonBoth(s, "title");
        if (JsonBool(s, "skipped"))
            item.line += Tx(" (skipped)", " (đã bỏ)");
        else if (item.done)
            item.line += Tx(" (done)", " (xong)");
        else if (JsonBool(s, "optional"))
            item.line += Tx(" (optional)", " (không bắt buộc)");
        if (showSteps)
            steps.push_back(std::move(item));
    }
    const bool running = !step->empty();

    const int value = JsonInt(current, "value");
    const int target = std::max(1, JsonInt(current, "target", 1));
    const std::string kind = JsonStr(*step, "kind");
    const bool counted = kind == "KillMonsters" || kind == "UseItem" || kind == "UseSkill" || kind == "LearnSkill" ||
                         kind == "AddStatPoints" || kind == "ReachLevel";
    const int total = JsonInt(j, "total");
    std::string reward = RewardText(Part(*step, "reward"), true);
    if (!reward.empty())
        reward = Tx("Reward: ", "Phần thưởng: ") + reward;
    std::string final = showSteps ? RewardText(Part(j, "final"), true) : std::string{};
    if (!final.empty())
        final = Tx("When every step is done: ", "Khi xong mọi bước: ") + final;

    std::vector<OnboardingOwedItem> owed;
    for (const auto& o : JsonList(j, "owed"))
    {
        const std::string owedKind = JsonStr(o, "kind");
        std::string line = owedKind == "kit"     ? std::string(Tx("Starter kit", "Quà tân thủ"))
                           : owedKind == "final" ? std::string(Tx("New-player guide finished", "Hoàn thành hướng dẫn tân thủ"))
                                                 : JsonBoth(o, "title");
        std::string goods = RewardText(o, true);
        if (const int minutes = JsonInt(o, "buffMinutes"); minutes > 0)
            goods += (goods.empty() ? "" : ", ") + Fill(Tx("an EXP buff for %s minutes", "bùa tăng kinh nghiệm trong %s phút"),
                                                       {std::to_string(minutes)});
        owed.push_back({line + ": " + goods});
    }

    std::string statusText;
    if (status == "done")
        statusText = Tx("You finished the new-player guide. Good hunting!",
                        "Bạn đã hoàn thành hướng dẫn tân thủ. Chúc săn vui!");
    else if (status == "skipped")
        statusText = Tx("You skipped the new-player guide.", "Bạn đã bỏ qua hướng dẫn tân thủ.");
    else if (status == "off")
        statusText = Tx("The new-player guide is switched off right now.", "Hướng dẫn tân thủ hiện đang tắt.");
    else if (status == "none")
        statusText = Tx("The new-player guide is for new characters.", "Hướng dẫn tân thủ dành cho nhân vật mới.");

    SyncField(b, &OnboardingRmlModel::loading, "loading", false);
    SyncField(b, &OnboardingRmlModel::running, "running", running);
    SyncField(b, &OnboardingRmlModel::stepHead, "step_head",
              Rml::String(Fill(Tx("Step %s of %s", "Bước %s / %s"),
                               {std::to_string(std::min(JsonInt(j, "done") + 1, total)), std::to_string(total)})));
    SyncField(b, &OnboardingRmlModel::stepTitle, "step_title", Rml::String(JsonBoth(*step, "title")));
    SyncField(b, &OnboardingRmlModel::stepHint, "step_hint", Rml::String(JsonBoth(*step, "hint")));
    SyncField(b, &OnboardingRmlModel::whereText, "where_text", Rml::String(running ? WhereText(Part(current, "where")) : ""));
    SyncField(b, &OnboardingRmlModel::countText, "count_text",
              Rml::String(counted           ? Grouped(value) + " / " + Grouped(target)
                          : value >= target ? std::string(Tx("Done", "Xong"))
                                            : std::string(Tx("Not yet", "Chưa xong"))));
    SyncField(b, &OnboardingRmlModel::progressWidth, "width", Rml::String(Percent(value, target)));
    SyncField(b, &OnboardingRmlModel::rewardText, "reward_text", Rml::String(reward));
    SyncField(b, &OnboardingRmlModel::statusText, "status_text", Rml::String(statusText));
    SyncField(b, &OnboardingRmlModel::finalText, "final_text", Rml::String(final));
    SyncField(b, &OnboardingRmlModel::canSkipStep, "can_skip_step", running && JsonBool(*step, "optional"));
    SyncField(b, &OnboardingRmlModel::hasOwed, "has_owed", !owed.empty());
    SyncField(b, &OnboardingRmlModel::hasSteps, "has_steps", !steps.empty());
    SyncField(b, &OnboardingRmlModel::owed, "owed", std::move(owed));
    SyncField(b, &OnboardingRmlModel::steps, "steps", std::move(steps));
    return true;
}

CHnmoMissionsWindow& CHnmoMissionsWindow::Instance()
{
    static CHnmoMissionsWindow s_instance;
    return s_instance;
}

void CHnmoMissionsWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoMissionsRequest();
}

void CHnmoMissionsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoMissionsWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoMissionsWindow::BindModel(Rml::DataModelConstructor& c, MissionsRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<MissionRowItem>();
    rowStruct.RegisterMember("id", &MissionRowItem::id);
    rowStruct.RegisterMember("title", &MissionRowItem::title);
    rowStruct.RegisterMember("reward", &MissionRowItem::reward);
    rowStruct.RegisterMember("count", &MissionRowItem::count);
    rowStruct.RegisterMember("width", &MissionRowItem::fillWidth);
    rowStruct.RegisterMember("state", &MissionRowItem::state);
    rowStruct.RegisterMember("done", &MissionRowItem::done);
    rowStruct.RegisterMember("claimable", &MissionRowItem::claimable);
    rowStruct.RegisterMember("claimed", &MissionRowItem::claimed);
    c.RegisterArray<std::vector<MissionRowItem>>();

    auto dayStruct = c.RegisterStruct<MissionDayItem>();
    dayStruct.RegisterMember("label", &MissionDayItem::label);
    dayStruct.RegisterMember("coins", &MissionDayItem::coins);
    dayStruct.RegisterMember("claimed", &MissionDayItem::claimed);
    dayStruct.RegisterMember("next", &MissionDayItem::next);
    dayStruct.RegisterMember("big", &MissionDayItem::big);
    c.RegisterArray<std::vector<MissionDayItem>>();

    c.Bind("title", &model.title);
    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("streak_claimable", &model.streakClaimable);
    c.Bind("calendar_on", &model.calendarOn);
    c.Bind("calendar_claimable", &model.calendarClaimable);
    c.Bind("online_on", &model.onlineOn);
    c.Bind("milestones_on", &model.milestonesOn);
    c.Bind("invite_on", &model.inviteOn);
    c.Bind("can_invite", &model.canInvite);
    c.Bind("tab", &model.tab);
    c.Bind("daily_label", &model.dailyLabel);
    c.Bind("weekly_label", &model.weeklyLabel);
    c.Bind("coins_label", &model.coinsLabel);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("reset_text", &model.resetText);
    c.Bind("streak_head", &model.streakHead);
    c.Bind("streak_text", &model.streakText);
    c.Bind("calendar_head", &model.calendarHead);
    c.Bind("calendar_text", &model.calendarText);
    c.Bind("earned_head", &model.earnedHead);
    c.Bind("online_text", &model.onlineText);
    c.Bind("earned_text", &model.earnedText);
    c.Bind("milestones_text", &model.milestonesText);
    c.Bind("invite_head", &model.inviteHead);
    c.Bind("invite_text", &model.inviteText);
    c.Bind("invite_code", &model.inviteCode);
    c.Bind("invite_button", &model.inviteButton);
    c.Bind("invite_input", &model.inviteInput);
    c.Bind("invite_placeholder", &model.invitePlaceholder);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);
    c.Bind("days", &model.days);

    c.BindEventCallback("mi_tab", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            ShowTab(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("mi_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (SocketClient != nullptr && !args.empty())
        {
            const std::u16string id = Utf8ToU16(args[0].Get<Rml::String>());
            SocketClient->ToGameServer()->SendHnmoMissionsAction(HnmoMissionsActionType::ClaimMission, id.c_str());
        }
    });
    c.BindEventCallback("mi_streak", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMissionsAction(HnmoMissionsActionType::ClaimStreak, u"");
    });
    c.BindEventCallback("mi_calendar", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMissionsAction(HnmoMissionsActionType::ClaimCalendar, u"");
    });
    c.BindEventCallback("mi_invite", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        const std::u16string code = Utf8ToU16(m_View.Binder().GetModel().inviteInput);
        if (SocketClient != nullptr && !code.empty())
            SocketClient->ToGameServer()->SendHnmoMissionsAction(HnmoMissionsActionType::EnterInvite, code.c_str());
    });
    c.BindEventCallback("mi_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMissionsWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &MissionsRmlModel::title, "title", Tx("Missions", "Nhiệm vụ ngày"));
    SyncField(b, &MissionsRmlModel::dailyLabel, "daily_label", Tx("Daily", "Hằng ngày"));
    SyncField(b, &MissionsRmlModel::weeklyLabel, "weekly_label", Tx("Weekly", "Hằng tuần"));
    SyncField(b, &MissionsRmlModel::coinsLabel, "coins_label", ShowsCoins() ? Tx("Coins", "Xu") : Tx("Streak", "Chuỗi ngày"));
    SyncField(b, &MissionsRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &MissionsRmlModel::emptyLabel, "empty_label", Tx("No missions right now.", "Hiện chưa có nhiệm vụ nào."));
    SyncField(b, &MissionsRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &MissionsRmlModel::streakHead, "streak_head", Tx("Daily streak", "Chuỗi ngày liên tục"));
    SyncField(b, &MissionsRmlModel::calendarHead, "calendar_head", Tx("Login calendar", "Lịch đăng nhập"));
    SyncField(b, &MissionsRmlModel::earnedHead, "earned_head",
              ShowsCoins() ? Tx("Earned coins today", "Xu kiếm được hôm nay") : Rml::String());
    SyncField(b, &MissionsRmlModel::inviteHead, "invite_head", Tx("Invite a friend", "Mời bạn bè"));
    SyncField(b, &MissionsRmlModel::inviteButton, "invite_button", Tx("Send code", "Gửi mã"));
    SyncField(b, &MissionsRmlModel::invitePlaceholder, "invite_placeholder",
              Tx("Friend's code or character name", "Mã của bạn bè hoặc tên nhân vật"));
    SyncField(b, &MissionsRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoMissionsWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;

    m_View.Ensure();
    RefreshLabels();
    m_Board = std::move(j);
    SyncField(m_View.Binder(), &MissionsRmlModel::loading, "loading", false);
    Fill();
    return true;
}

void CHnmoMissionsWindow::ShowTab(const std::string& tab)
{
    SyncField(m_View.Binder(), &MissionsRmlModel::tab, "tab", Rml::String(tab));
    Fill();
}

void CHnmoMissionsWindow::Fill()
{
    auto& b = m_View.Binder();
    if (b.GetModel().loading)
        return;
    const std::string tab = b.GetModel().tab;
    const std::string answer = MissionAnswer(m_Board);

    std::vector<MissionRowItem> rows;
    for (const auto& mission : JsonList(m_Board, "missions"))
    {
        if (JsonStr(mission, "period") != tab)
            continue;
        const std::int64_t value = JsonLong(mission, "value");
        const std::int64_t target = std::max<std::int64_t>(1, JsonLong(mission, "target"));
        MissionRowItem row;
        row.id = JsonStr(mission, "id");
        row.title = JsonBoth(mission, "title");
        row.reward = RewardText(Part(mission, "reward"), true);
        row.count = Grouped(value) + " / " + Grouped(target);
        row.fillWidth = Percent(value, target);
        row.done = value >= target;
        row.claimed = JsonBool(mission, "claimed");
        row.claimable = row.done && !row.claimed;
        row.state = row.claimed ? Tx("Claimed", "Đã nhận") : Tx("In progress", "Đang làm");
        rows.push_back(std::move(row));
    }
    const std::int64_t next = JsonLong(m_Board, tab == "weekly" ? "nextWeekly" : "nextDaily");
    SyncField(b, &MissionsRmlModel::resetText, "reset_text",
              Rml::String(!answer.empty() ? answer
                                          : hnmo::Fill(Tx("Starts again in %s", "Bắt đầu lại sau %s"),
                                                 {TimeLeft(next - JsonLong(m_Board, "now"))})));
    SyncField(b, &MissionsRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &MissionsRmlModel::rows, "rows", std::move(rows));

    const auto& streak = Part(m_Board, "streak");
    std::string streakText = Tx("There are no daily missions.", "Không có nhiệm vụ hằng ngày.");
    if (const int required = JsonInt(streak, "required"); required > 0)
        streakText = hnmo::Fill(Tx("%s days in a row (finish %s daily missions a day). Every %s days: %s",
                             "%s ngày liên tục (hoàn thành %s nhiệm vụ ngày mỗi ngày). Mỗi %s ngày: %s"),
                          {std::to_string(JsonInt(streak, "days")), std::to_string(required),
                           std::to_string(JsonInt(streak, "bonusDay")), RewardText(Part(streak, "bonus"), true)});
    if (!answer.empty())
        streakText = answer + "\n" + streakText;
    SyncField(b, &MissionsRmlModel::streakText, "streak_text", Rml::String(streakText));
    SyncField(b, &MissionsRmlModel::streakClaimable, "streak_claimable", JsonBool(streak, "bonusClaimable"));

    // Coins are for a season with a cash shop (not Classic).
    const bool coinsShown = ShowsCoins();
    const auto& calendar = Part(m_Board, "calendar");
    const int claimedDays = JsonInt(calendar, "claimedDays");
    const bool claimedToday = JsonBool(calendar, "claimedToday");
    std::vector<MissionDayItem> days;
    const auto& rewards = JsonList(calendar, "rewards");
    for (std::size_t i = 0; i < rewards.size(); ++i)
    {
        const int coins = rewards[i].is_number_integer() ? rewards[i].get<int>() : 0;
        const int first = rewards[0].is_number_integer() ? rewards[0].get<int>() : 0;
        const int day = static_cast<int>(i);
        days.push_back({Tx("Day ", "Ngày ") + std::to_string(day + 1), std::to_string(coins), day < claimedDays,
                        !claimedToday && day == claimedDays, coins > first});
    }
    SyncField(b, &MissionsRmlModel::calendarOn, "calendar_on", JsonBool(calendar, "enabled") && coinsShown);
    SyncField(b, &MissionsRmlModel::calendarClaimable, "calendar_claimable", !claimedToday);
    SyncField(b, &MissionsRmlModel::calendarText, "calendar_text",
              Rml::String(hnmo::Fill(claimedToday ? Tx("Today is claimed. Days this month: %s.",
                                                 "Đã nhận hôm nay. Số ngày tháng này: %s.")
                                            : Tx("Claim today's reward. Days this month: %s.",
                                                 "Nhận thưởng hôm nay. Số ngày tháng này: %s."),
                               {std::to_string(claimedDays)})));
    SyncField(b, &MissionsRmlModel::days, "days", std::move(days));

    const auto& online = Part(m_Board, "online");
    SyncField(b, &MissionsRmlModel::onlineOn, "online_on", JsonBool(online, "enabled") && coinsShown);
    SyncField(b, &MissionsRmlModel::onlineText, "online_text",
              Rml::String(hnmo::Fill(Tx("Online time: %s / %s %s today (%s per hour%s).",
                                  "Thời gian trực tuyến: %s / %s %s hôm nay (%s mỗi giờ%s)."),
                               {std::to_string(JsonInt(online, "coinsToday")), std::to_string(JsonInt(online, "cap")),
                                CoinName(JsonStr(online, "coinType")), std::to_string(JsonInt(online, "coinsPerHour")),
                                JsonBool(online, "autoPlayHalf")
                                    ? std::string(Tx(", auto play counts half", ", tự động chơi tính một nửa"))
                                    : std::string{}})));
    const auto& earned = Part(m_Board, "earned");
    std::string earnedText = hnmo::Fill(Tx("All earned coins today: %s / %s.", "Tổng xu kiếm được hôm nay: %s / %s."),
                                  {std::to_string(JsonInt(earned, "today")), std::to_string(JsonInt(earned, "cap"))});
    if (const int owed = JsonInt(earned, "owed"); owed > 0)
        earnedText += hnmo::Fill(Tx(" %s more come on the next days.", " Còn %s xu sẽ được cộng vào những ngày tới."),
                           {std::to_string(owed)});
    SyncField(b, &MissionsRmlModel::earnedText, "earned_text", Rml::String(coinsShown ? earnedText : std::string{}));

    const auto& milestones = Part(m_Board, "milestones");
    std::string levels;
    for (const auto& level : JsonList(milestones, "levels"))
        levels += (levels.empty() ? "" : ", ") + std::to_string(JsonInt(level, "level")) + " (" +
                  std::to_string(JsonInt(level, "coins")) + ")";
    SyncField(b, &MissionsRmlModel::milestonesOn, "milestones_on", JsonBool(milestones, "enabled") && coinsShown);
    SyncField(b, &MissionsRmlModel::milestonesText, "milestones_text",
              Rml::String(hnmo::Fill(Tx("Levels %s and each reset (%s) pay once per character.",
                                  "Cấp %s và mỗi lần reset (%s) được thưởng một lần cho mỗi nhân vật."),
                               {levels, std::to_string(JsonInt(milestones, "coinsPerReset"))})));

    const auto& invite = Part(m_Board, "invite");
    const std::string invitedBy = JsonStr(invite, "invitedBy");
    std::string code = Tx("Your code: ", "Mã của bạn: ") + JsonStr(invite, "code", "-");
    if (!invitedBy.empty())
        code += Tx(" - Invited by: ", " - Được mời bởi: ") + invitedBy;
    SyncField(b, &MissionsRmlModel::inviteOn, "invite_on", JsonBool(invite, "enabled") && coinsShown);
    SyncField(b, &MissionsRmlModel::canInvite, "can_invite", invitedBy.empty());
    SyncField(b, &MissionsRmlModel::inviteCode, "invite_code", Rml::String(code));
    SyncField(b, &MissionsRmlModel::inviteText, "invite_text",
              Rml::String(hnmo::Fill(Tx("When a friend you invited reaches level %s, you get %s %s (and the friend %s).",
                                  "Khi bạn bè được bạn mời đạt cấp %s, bạn nhận %s %s (và bạn bè nhận %s)."),
                               {std::to_string(JsonInt(invite, "requiredLevel")),
                                std::to_string(JsonInt(invite, "inviterCoins")), CoinName(JsonStr(invite, "coinType")),
                                std::to_string(JsonInt(invite, "invitedCoins"))})));
}

CHnmoGuideWindow& CHnmoGuideWindow::Instance()
{
    static CHnmoGuideWindow s_instance;
    return s_instance;
}

void CHnmoGuideWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    SyncContent();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoGuideWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoGuideWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoGuideWindow::BindModel(Rml::DataModelConstructor& c, GuideRmlModel& model)
{
    auto secStruct = c.RegisterStruct<GuideSectionItem>();
    secStruct.RegisterMember("heading", &GuideSectionItem::heading);
    secStruct.RegisterMember("body", &GuideSectionItem::body);
    c.RegisterArray<std::vector<GuideSectionItem>>();

    c.Bind("title", &model.title);
    c.Bind("onboarding_label", &model.onboardingLabel);
    c.Bind("missions_label", &model.missionsLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("sections", &model.sections);
    c.Bind("has_onboarding", &model.hasOnboarding);
    c.Bind("has_missions", &model.hasMissions);

    c.BindEventCallback("guide_onboarding", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        Close();
        CHnmoOnboardingWindow::Instance().Open();
    });
    c.BindEventCallback("guide_missions", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        Close();
        CHnmoMissionsWindow::Instance().Open();
    });
    c.BindEventCallback("guide_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoGuideWindow::SyncContent()
{
    auto& b = m_View.Binder();
    for (const HnmoWindow& window : HnmoWindows())
    {
        if (std::string_view(window.name) == "onboarding")
            SyncField(b, &GuideRmlModel::hasOnboarding, "has_onboarding", OffersNow(window));
        if (std::string_view(window.name) == "missions")
            SyncField(b, &GuideRmlModel::hasMissions, "has_missions", OffersNow(window));
    }
    SyncField(b, &GuideRmlModel::title, "title", Tx("Guide", "Cẩm nang"));
    SyncField(b, &GuideRmlModel::onboardingLabel, "onboarding_label", Tx("New-player guide", "Hướng dẫn tân thủ"));
    SyncField(b, &GuideRmlModel::missionsLabel, "missions_label", Tx("Missions", "Nhiệm vụ ngày"));
    SyncField(b, &GuideRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));

    std::vector<GuideSectionItem> sections{
        {Tx("Controls", "Điều khiển"),
         Tx("M: Warp | I/V: Inventory | C: Character | Z: Auto play | F1: Help. "
            "U opens the window menu, with all HNMO windows. Press F1 twice for the key of each window.",
            "M: Dịch chuyển | I/V: Túi đồ | C: Nhân vật | Z: Treo máy | F1: Trợ giúp. "
            "Phím U mở menu cửa sổ, có đủ các cửa sổ HNMO. Bấm F1 hai lần để xem phím của từng cửa sổ.")},
        {Tx("Getting Started", "Bắt đầu chơi"),
         Tx("Equip your starter weapon, talk to Elf Soldier for quests, and follow the New-player guide.",
            "Trang bị vũ khí khởi đầu, nói chuyện với Nữ Chiến Binh (Elf Soldier) để nhận nhiệm vụ và theo hướng dẫn tân thủ.")},
        {Tx("Events & Bosses", "Sự kiện & Boss"),
         Tx("Check the Timetable and World Boss windows for live Blood Castle, Chaos Castle, and boss timers.",
            "Xem lịch sự kiện và Boss thế giới để theo dõi Huyết Lâu, Hỗn Nguyên Lâu và thời gian boss.")},
    };
    SyncField(b, &GuideRmlModel::sections, "sections", std::move(sections));
}
} // namespace mu::ui::hnmo
