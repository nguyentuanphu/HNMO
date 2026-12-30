#include "stdafx.h"
#include "UI/Hnmo/HnmoStatWindows.h"

#include "Character/CharacterManager.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <utility>

namespace mu::ui::hnmo
{
namespace
{
constexpr std::size_t kCommand = 4;

std::string StatName(std::size_t stat)
{
    switch (stat)
    {
    case 0:
        return Tx("Strength", "Sức mạnh");
    case 1:
        return Tx("Agility", "Nhanh nhẹn");
    case 2:
        return Tx("Vitality", "Thể lực");
    case 3:
        return Tx("Energy", "Năng lượng");
    default:
        return Tx("Command", "Mệnh Lệnh");
    }
}

int Planned(const StatPoints& draft)
{
    int total = 0;
    for (const int points : draft)
        total += points;
    return total;
}
} // namespace

int StatRoom(const StatPoints& draft, std::size_t stat, int available)
{
    return std::max(0, available - (Planned(draft) - draft[stat]));
}

int TypedPoints(const std::string& text, int room)
{
    int value = 0;
    for (const char sign : text)
    {
        if (sign < '0' || sign > '9')
            continue;
        if (value >= room)
            return room; // more digits only make it larger
        value = std::min(value * 10 + (sign - '0'), room);
    }
    return value;
}

std::string StatPayload(const StatPoints& draft)
{
    nlohmann::json payload;
    payload["str"] = draft[0];
    payload["agi"] = draft[1];
    payload["vit"] = draft[2];
    payload["ene"] = draft[3];
    payload["cmd"] = draft[kCommand];
    return payload.dump();
}

CHnmoAddStatsWindow& CHnmoAddStatsWindow::Instance()
{
    static CHnmoAddStatsWindow s_instance;
    return s_instance;
}

void CHnmoAddStatsWindow::Open()
{
    m_Open = true;
    m_Draft = {};
    m_View.Ensure();
    Tick();
    Refresh();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoAddStatsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoAddStatsWindow::Tick()
{
    if (!m_Open || CharacterAttribute == nullptr || Hero == nullptr)
        return;
    const StatPoints current{static_cast<int>(CharacterAttribute->Strength),
                             static_cast<int>(CharacterAttribute->Dexterity),
                             static_cast<int>(CharacterAttribute->Vitality),
                             static_cast<int>(CharacterAttribute->Energy),
                             static_cast<int>(CharacterAttribute->Charisma)};
    Show(current, static_cast<int>(CharacterAttribute->LevelUpPoint),
         gCharacterManager.GetBaseClass(Hero->Class) == CLASS_DARK_LORD);
}

void CHnmoAddStatsWindow::Show(const StatPoints& current, int available, bool hasCommand)
{
    if (current == m_Current && available == m_Available && hasCommand == m_HasCommand)
        return;
    m_Current = current;
    m_Available = std::max(0, available);
    m_HasCommand = hasCommand;
    if (!hasCommand)
        m_Draft[kCommand] = 0;
    // Points spent elsewhere meanwhile (the character window, a chat command) are no longer free.
    for (std::size_t stat = 0; stat < m_Draft.size(); ++stat)
        m_Draft[stat] = std::min(m_Draft[stat], StatRoom(m_Draft, stat, m_Available));
    Refresh();
}

bool CHnmoAddStatsWindow::Has(int stat) const
{
    return stat >= 0 && stat < static_cast<int>(m_HasCommand ? kCommand + 1 : kCommand);
}

void CHnmoAddStatsWindow::Type(int stat, const std::string& text)
{
    if (!Has(stat))
        return;
    m_Draft[stat] = TypedPoints(text, StatRoom(m_Draft, stat, m_Available));
    // The field holds what was typed: it is written again even where the number stays the same.
    auto& rows = m_View.Binder().GetModel().rows;
    if (stat < static_cast<int>(rows.size()))
        rows[stat].amount = text;
    Refresh();
}

void CHnmoAddStatsWindow::Add(int stat, int points)
{
    if (!Has(stat) || points <= 0)
        return;
    const int room = StatRoom(m_Draft, stat, m_Available);
    m_Draft[stat] = points >= room - m_Draft[stat] ? room : m_Draft[stat] + points;
    Refresh();
}

void CHnmoAddStatsWindow::FillUp(int stat)
{
    if (!Has(stat))
        return;
    m_Draft[stat] = StatRoom(m_Draft, stat, m_Available);
    Refresh();
}

void CHnmoAddStatsWindow::ResetDraft()
{
    m_Draft = {};
    Refresh();
}

void CHnmoAddStatsWindow::Apply()
{
    const int total = Planned(m_Draft);
    if (total <= 0 || total > m_Available)
        return;
    const std::string payload = StatPayload(m_Draft);
    if (m_SenderForTesting)
        m_SenderForTesting(payload);
    else if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoRankingCommand(1, Utf8ToU16(payload).c_str());
    ResetDraft();
}

void CHnmoAddStatsWindow::BindModel(Rml::DataModelConstructor& c, AddStatsRmlModel& model)
{
    auto row = c.RegisterStruct<AddStatRowItem>();
    row.RegisterMember("stat", &AddStatRowItem::stat);
    row.RegisterMember("name", &AddStatRowItem::name);
    row.RegisterMember("change", &AddStatRowItem::change);
    row.RegisterMember("amount", &AddStatRowItem::amount);
    c.RegisterArray<std::vector<AddStatRowItem>>();

    c.Bind("title", &model.title);
    c.Bind("can_add", &model.canAdd);
    c.Bind("can_apply", &model.canApply);
    c.Bind("points_text", &model.pointsText);
    c.Bind("max_label", &model.maxLabel);
    c.Bind("reset_label", &model.resetLabel);
    c.Bind("apply_label", &model.applyLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("as_typed", [this](Rml::DataModelHandle, Rml::Event& event, const Rml::VariantList& args) {
        if (!args.empty())
            Type(args[0].Get<int>(-1), event.GetParameter<Rml::String>("value", ""));
    });
    c.BindEventCallback("as_add", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.size() > 1)
            Add(args[0].Get<int>(-1), args[1].Get<int>(0));
    });
    c.BindEventCallback("as_max", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            FillUp(args[0].Get<int>(-1));
    });
    c.BindEventCallback("as_reset", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ResetDraft(); });
    c.BindEventCallback("as_apply", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Apply(); });
    c.BindEventCallback("as_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoAddStatsWindow::Refresh()
{
    m_View.Ensure();
    const int total = Planned(m_Draft);
    std::vector<AddStatRowItem> rows;
    for (int stat = 0; Has(stat); ++stat)
    {
        std::string change = Grouped(m_Current[stat]);
        if (m_Draft[stat] > 0)
            change += " -> " + Grouped(m_Current[stat] + m_Draft[stat]);
        rows.push_back({stat, StatName(stat), change, std::to_string(m_Draft[stat])});
    }

    auto& b = m_View.Binder();
    SyncField(b, &AddStatsRmlModel::title, "title", Tx("Add stats", "Cộng điểm"));
    SyncField(b, &AddStatsRmlModel::pointsText, "points_text",
              Rml::String(hnmo::Fill(Tx("Free points: %s, left: %s", "Điểm hiện có: %s, còn lại: %s"),
                                     {Grouped(m_Available), Grouped(m_Available - total)})));
    SyncField(b, &AddStatsRmlModel::maxLabel, "max_label", Tx("Max", "Tối đa"));
    SyncField(b, &AddStatsRmlModel::resetLabel, "reset_label", Tx("Reset", "Đặt lại"));
    SyncField(b, &AddStatsRmlModel::applyLabel, "apply_label", Tx("Add", "Cộng"));
    SyncField(b, &AddStatsRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
    SyncField(b, &AddStatsRmlModel::canAdd, "can_add", total < m_Available);
    SyncField(b, &AddStatsRmlModel::canApply, "can_apply", total > 0);
    SyncField(b, &AddStatsRmlModel::rows, "rows", std::move(rows));
}

CHnmoTopUpMilestonesWindow& CHnmoTopUpMilestonesWindow::Instance()
{
    static CHnmoTopUpMilestonesWindow s_instance;
    return s_instance;
}

void CHnmoTopUpMilestonesWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    SyncField(m_View.Binder(), &TopUpMilestonesRmlModel::messageText, "message_text", Rml::String());
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    Send(Command::Request);
}

void CHnmoTopUpMilestonesWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoTopUpMilestonesWindow::Send(Command command, const std::string& argument)
{
    if (m_SenderForTesting)
    {
        m_SenderForTesting(command, argument);
        return;
    }
    if (SocketClient == nullptr)
        return;
    const auto action = command == Command::Claim      ? HnmoTopUpMilestonesActionType::Claim
                        : command == Command::TakeOwed ? HnmoTopUpMilestonesActionType::TakeOwed
                                                       : HnmoTopUpMilestonesActionType::Request;
    SocketClient->ToGameServer()->SendHnmoTopUpMilestonesCommand(action, Utf8ToU16(argument).c_str());
}

void CHnmoTopUpMilestonesWindow::Claim(const std::string& id)
{
    const auto& rows = m_View.GetModel().rows;
    if (std::any_of(rows.begin(), rows.end(), [&id](const auto& row) { return row.id == id && row.claimable; }))
        Send(Command::Claim, id);
}

void CHnmoTopUpMilestonesWindow::TakeOwed()
{
    if (m_View.GetModel().hasOwed)
        Send(Command::TakeOwed);
}

void CHnmoTopUpMilestonesWindow::BindModel(Rml::DataModelConstructor& c, TopUpMilestonesRmlModel& model)
{
    auto row = c.RegisterStruct<TopUpStepItem>();
    row.RegisterMember("id", &TopUpStepItem::id);
    row.RegisterMember("name", &TopUpStepItem::name);
    row.RegisterMember("reward", &TopUpStepItem::reward);
    row.RegisterMember("state", &TopUpStepItem::state);
    row.RegisterMember("claimable", &TopUpStepItem::claimable);
    row.RegisterMember("claimed", &TopUpStepItem::claimed);
    c.RegisterArray<std::vector<TopUpStepItem>>();

    c.Bind("title", &model.title);
    c.Bind("loading", &model.loading);
    c.Bind("is_off", &model.isOff);
    c.Bind("has_owed", &model.hasOwed);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("off_label", &model.offLabel);
    c.Bind("total_text", &model.totalText);
    c.Bind("next_text", &model.nextText);
    c.Bind("width", &model.width);
    c.Bind("hint_text", &model.hintText);
    c.Bind("owed_head", &model.owedHead);
    c.Bind("take_label", &model.takeLabel);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("message_text", &model.messageText);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("tm_claim", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            Claim(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("tm_take", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { TakeOwed(); });
    c.BindEventCallback("tm_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoTopUpMilestonesWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &TopUpMilestonesRmlModel::title, "title", Tx("Top-up milestones", "Thưởng mốc nạp"));
    SyncField(b, &TopUpMilestonesRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &TopUpMilestonesRmlModel::offLabel, "off_label",
              Tx("The top-up milestones are off on this server.", "Thưởng mốc nạp đang tắt trên server này."));
    SyncField(b, &TopUpMilestonesRmlModel::hintText, "hint_text",
              Tx("Top up on the website to raise your total.", "Nạp trên website để tăng tổng nạp."));
    SyncField(b, &TopUpMilestonesRmlModel::takeLabel, "take_label", Tx("Take", "Nhận"));
    SyncField(b, &TopUpMilestonesRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &TopUpMilestonesRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoTopUpMilestonesWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();

    const std::int64_t total = JsonLong(j, "totalVnd");
    const std::int64_t next = JsonLong(j, "nextThresholdVnd"); // null once every step is reached
    std::vector<TopUpStepItem> rows;
    for (const auto& step : JsonList(j, "steps"))
    {
        nlohmann::json reward = step;
        if (reward.contains("items") && reward["items"].is_array())
        {
            for (auto& item : reward["items"])
                item["count"] = JsonInt(item, "quantity", 1); // the other rewards call it so
        }
        TopUpStepItem row;
        row.id = JsonStr(step, "id");
        row.name = Grouped(JsonLong(step, "thresholdVnd")) + " VND";
        if (const std::string title = JsonBoth(step, "title"); !title.empty())
            row.name += " - " + title;
        row.reward = RewardText(reward, true);
        row.claimed = JsonBool(step, "claimed");
        row.claimable = !row.claimed && JsonBool(step, "claimable");
        row.state = row.claimed ? Tx("Claimed", "Đã nhận") : Tx("Not reached", "Chưa đạt");
        rows.push_back(std::move(row));
    }

    const std::size_t owed = JsonList(j, "owed").size();
    const int percent = next > 0 ? static_cast<int>(std::clamp<std::int64_t>(total * 100 / next, 0, 100)) : 100;
    auto& b = m_View.Binder();
    SyncField(b, &TopUpMilestonesRmlModel::loading, "loading", false);
    SyncField(b, &TopUpMilestonesRmlModel::isOff, "is_off", !JsonBool(j, "enabled"));
    SyncField(b, &TopUpMilestonesRmlModel::totalText, "total_text",
              Rml::String(Fill(Tx("Confirmed total: %s VND", "Tổng nạp đã xác nhận: %s VND"), {Grouped(total)})));
    SyncField(b, &TopUpMilestonesRmlModel::nextText, "next_text",
              next > 0 ? Rml::String(Fill(Tx("Next milestone: %s VND", "Mốc tiếp theo: %s VND"), {Grouped(next)}))
                       : Tx("You reached every milestone.", "Bạn đã đạt tất cả các mốc."));
    SyncField(b, &TopUpMilestonesRmlModel::width, "width", Rml::String(std::to_string(percent) + "%"));
    SyncField(b, &TopUpMilestonesRmlModel::hasOwed, "has_owed", owed > 0);
    SyncField(b, &TopUpMilestonesRmlModel::owedHead, "owed_head",
              Rml::String(Fill(Tx("Rewards waiting for room in your bag: %s", "Phần thưởng đang chờ chỗ trống trong túi: %s"),
                               {std::to_string(owed)})));
    SyncField(b, &TopUpMilestonesRmlModel::messageText, "message_text", Rml::String(JsonBoth(j, "message")));
    SyncField(b, &TopUpMilestonesRmlModel::rows, "rows", std::move(rows));
    return true;
}
} // namespace mu::ui::hnmo
