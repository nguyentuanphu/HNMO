#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup2Windows.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <cstdio>

namespace mu::ui::hnmo
{
CHnmoOnboardingWindow& CHnmoOnboardingWindow::Instance()
{
    static CHnmoOnboardingWindow s_instance;
    return s_instance;
}

void CHnmoOnboardingWindow::Open()
{
    m_Open = true;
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
    c.BindEventCallback("ob_skip", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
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
    SyncField(b, &OnboardingRmlModel::owedHead, "owed_head", Tx("Pending rewards", "Phần thưởng chờ nhận"));
    SyncField(b, &OnboardingRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &OnboardingRmlModel::stepsHead, "steps_head", Tx("All steps", "Tất cả các bước"));
    SyncField(b, &OnboardingRmlModel::skipStepLabel, "skip_step_label", Tx("Skip step", "Bỏ qua bước"));
    SyncField(b, &OnboardingRmlModel::skipLabel, "skip_label", Tx("Skip guide", "Bỏ qua hướng dẫn"));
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
    const bool vi = IsVietnamese();

    const bool active = JsonBool(j, "active", false);
    const std::string title = JsonStr(j, vi ? "titleVi" : "titleEn", JsonStr(j, "titleEn"));
    const std::string hint = JsonStr(j, vi ? "hintVi" : "hintEn", JsonStr(j, "hintEn"));
    const std::string where = JsonStr(j, vi ? "whereVi" : "whereEn", JsonStr(j, "whereEn"));
    const int current = JsonInt(j, "progress", 0);
    const int target = std::max(1, JsonInt(j, "target", 1));
    const int pct = std::clamp((current * 100) / target, 0, 100);

    char countBuf[64]{};
    std::snprintf(countBuf, sizeof(countBuf), "%d / %d", current, target);
    char pctBuf[16]{};
    std::snprintf(pctBuf, sizeof(pctBuf), "%d%%", pct);

    std::vector<OnboardingStepItem> steps;
    if (j.contains("steps") && j["steps"].is_array())
    {
        for (const auto& s : j["steps"])
        {
            OnboardingStepItem item;
            item.id = JsonStr(s, "id");
            item.line = JsonStr(s, vi ? "titleVi" : "titleEn", JsonStr(s, "titleEn"));
            item.done = JsonBool(s, "done", false);
            item.current = JsonBool(s, "current", false);
            steps.push_back(std::move(item));
        }
    }

    std::vector<OnboardingOwedItem> owed;
    if (j.contains("owed") && j["owed"].is_array())
    {
        for (const auto& o : j["owed"])
            owed.push_back({JsonStr(o, "text")});
    }

    SyncField(b, &OnboardingRmlModel::loading, "loading", false);
    SyncField(b, &OnboardingRmlModel::running, "running", active);
    SyncField(b, &OnboardingRmlModel::stepTitle, "step_title", title);
    SyncField(b, &OnboardingRmlModel::stepHint, "step_hint", hint);
    SyncField(b, &OnboardingRmlModel::whereText, "where_text", where);
    SyncField(b, &OnboardingRmlModel::countText, "count_text", Rml::String(countBuf));
    SyncField(b, &OnboardingRmlModel::progressWidth, "width", Rml::String(pctBuf));
    SyncField(b, &OnboardingRmlModel::rewardText, "reward_text", JsonStr(j, "reward"));
    SyncField(b, &OnboardingRmlModel::statusText, "status_text",
              active ? Rml::String{} : Tx("Guide complete.", "Đã hoàn thành hướng dẫn."));
    SyncField(b, &OnboardingRmlModel::canSkipStep, "can_skip_step", JsonBool(j, "canSkipStep", false));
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
            SyncField(m_View.Binder(), &MissionsRmlModel::tab, "tab", args[0].Get<Rml::String>());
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
    c.BindEventCallback("mi_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMissionsWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &MissionsRmlModel::title, "title", Tx("Missions", "Nhiệm vụ"));
    SyncField(b, &MissionsRmlModel::dailyLabel, "daily_label", Tx("Daily", "Hằng ngày"));
    SyncField(b, &MissionsRmlModel::weeklyLabel, "weekly_label", Tx("Weekly", "Hằng tuần"));
    SyncField(b, &MissionsRmlModel::coinsLabel, "coins_label", Tx("Coins", "Xu thưởng"));
    SyncField(b, &MissionsRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &MissionsRmlModel::emptyLabel, "empty_label", Tx("No missions available.", "Chưa có nhiệm vụ."));
    SyncField(b, &MissionsRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &MissionsRmlModel::streakHead, "streak_head", Tx("Daily Streak", "Chuỗi ngày"));
    SyncField(b, &MissionsRmlModel::calendarHead, "calendar_head", Tx("Login Calendar", "Lịch đăng nhập"));
    SyncField(b, &MissionsRmlModel::earnedHead, "earned_head", Tx("Earned Coins", "Xu đã nhận"));
    SyncField(b, &MissionsRmlModel::inviteHead, "invite_head", Tx("Invite Friends", "Mời bạn"));
    SyncField(b, &MissionsRmlModel::inviteButton, "invite_button", Tx("Copy Code", "Sao chép mã"));
    SyncField(b, &MissionsRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoMissionsWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;

    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();

    std::vector<MissionRowItem> rows;
    if (j.contains("missions") && j["missions"].is_array())
    {
        for (const auto& m : j["missions"])
        {
            MissionRowItem row;
            row.id = JsonStr(m, "id");
            row.title = JsonStr(m, vi ? "titleVi" : "titleEn", JsonStr(m, "titleEn"));
            row.reward = JsonStr(m, "reward");
            const int prog = JsonInt(m, "progress", 0);
            const int target = std::max(1, JsonInt(m, "target", 1));
            char cnt[48]{};
            std::snprintf(cnt, sizeof(cnt), "%d / %d", prog, target);
            row.count = cnt;
            char pct[16]{};
            std::snprintf(pct, sizeof(pct), "%d%%", std::clamp((prog * 100) / target, 0, 100));
            row.fillWidth = pct;
            row.done = JsonBool(m, "done", false);
            row.claimable = JsonBool(m, "claimable", false);
            row.claimed = JsonBool(m, "claimed", false);
            row.state = row.claimed ? Tx("Claimed", "Đã nhận") : (row.done ? Tx("Ready", "Sẵn sàng") : Tx("In progress", "Đang làm"));
            rows.push_back(std::move(row));
        }
    }

    SyncField(b, &MissionsRmlModel::loading, "loading", false);
    SyncField(b, &MissionsRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &MissionsRmlModel::rows, "rows", std::move(rows));
    SyncField(b, &MissionsRmlModel::streakClaimable, "streak_claimable", JsonBool(j, "streakClaimable", false));
    SyncField(b, &MissionsRmlModel::calendarOn, "calendar_on", JsonBool(j, "calendarOn", false));
    SyncField(b, &MissionsRmlModel::calendarClaimable, "calendar_claimable", JsonBool(j, "calendarClaimable", false));
    return true;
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
    SyncField(b, &GuideRmlModel::title, "title", Tx("Player Guide", "Hướng dẫn người chơi"));
    SyncField(b, &GuideRmlModel::onboardingLabel, "onboarding_label", Tx("New-player guide", "Hướng dẫn tân thủ"));
    SyncField(b, &GuideRmlModel::missionsLabel, "missions_label", Tx("Missions", "Nhiệm vụ"));
    SyncField(b, &GuideRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));

    std::vector<GuideSectionItem> sections{
        {Tx("Controls", "Điều khiển"),
         Tx("M: World Map | I/V: Inventory | C: Character | Z: Auto Play | Alt+U: VIP | F1: Guide",
            "M: Bản đồ | I/V: Túi đồ | C: Nhân vật | Z: Tự động đánh | Alt+U: VIP | F1: Hướng dẫn")},
        {Tx("Getting Started", "Bắt đầu chơi"),
         Tx("Equip your starter weapon, talk to Elf Soldier for quests, and follow the New-player guide.",
            "Trang bị vũ khí khởi đầu, nói chuyện với Elf Soldier để nhận nhiệm vụ và theo hướng dẫn tân thủ.")},
        {Tx("Events & Bosses", "Sự kiện & Boss"),
         Tx("Check the Timetable and World Boss windows for live Blood Castle, Chaos Castle, and boss timers.",
            "Xem lịch sự kiện và Boss thế giới để theo dõi Huyết Lâu, Hỗn Nguyên Lâu và thời gian boss.")},
    };
    SyncField(b, &GuideRmlModel::sections, "sections", std::move(sections));
}
} // namespace mu::ui::hnmo
