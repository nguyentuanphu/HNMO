#pragma once

// Two windows of the web game: many stat points at once, and the rewards for topping up.

#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlThemedView.h"

#include <array>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <string>
#include <vector>

namespace mu::ui::hnmo
{
// Strength, agility, vitality, energy, command: the order of the character window.
using StatPoints = std::array<int, 5>;

// The most points the row may hold: what the other rows leave of the free points, never less than nothing.
int StatRoom(const StatPoints& draft, std::size_t stat, int available);

// The number a player typed, between 0 and `room`; other signs are left out.
int TypedPoints(const std::string& text, int room);

// The answer to the server: {"str":10,"agi":0,...} (PlayerRankingEngine.PlanBulkAddStats).
std::string StatPayload(const StatPoints& draft);

struct AddStatRowItem
{
    int stat = 0;
    Rml::String name;
    Rml::String change; // "120 -> 170"
    Rml::String amount;
    bool operator==(const AddStatRowItem&) const = default;
};

struct AddStatsRmlModel
{
    bool canAdd = false;
    bool canApply = false;
    Rml::String title;
    Rml::String pointsText;
    Rml::String maxLabel;
    Rml::String resetLabel;
    Rml::String applyLabel;
    Rml::String closeLabel;
    std::vector<AddStatRowItem> rows;
};

class CHnmoAddStatsWindow
{
public:
    using PayloadSender = std::function<void(const std::string&)>;

    static CHnmoAddStatsWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    // Follows the character's points while the window is open.
    void Tick();

    void Show(const StatPoints& current, int available, bool hasCommand);
    void Type(int stat, const std::string& text);
    void Add(int stat, int points);
    void FillUp(int stat);
    void ResetDraft();
    void Apply();

    void SetSenderForTesting(PayloadSender sender) { m_SenderForTesting = std::move(sender); }
    const AddStatsRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoAddStatsWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, AddStatsRmlModel& model);
    void Refresh();
    bool Has(int stat) const;

    bool m_Open = false;
    bool m_HasCommand = false;
    int m_Available = 0;
    StatPoints m_Current{};
    StatPoints m_Draft{};
    PayloadSender m_SenderForTesting;
    UI::RmlBridge::ThemedView<AddStatsRmlModel> m_View{
        "add_stats_window",
        [this](Rml::DataModelConstructor& c, AddStatsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/add_stats_window.rml"}}};
};

struct TopUpStepItem
{
    Rml::String id;
    Rml::String name;
    Rml::String reward;
    Rml::String state;
    bool claimable = false;
    bool claimed = false;
    bool operator==(const TopUpStepItem&) const = default;
};

struct TopUpMilestonesRmlModel
{
    bool loading = true;
    bool isOff = false;
    bool hasOwed = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String offLabel;
    Rml::String totalText;
    Rml::String nextText;
    Rml::String width = "0%";
    Rml::String hintText;
    Rml::String owedHead;
    Rml::String takeLabel;
    Rml::String claimLabel;
    Rml::String messageText;
    Rml::String closeLabel;
    std::vector<TopUpStepItem> rows;
};

// The rewards of an account for its confirmed top-ups (F5 30 asks, F5 31 answers).
class CHnmoTopUpMilestonesWindow
{
public:
    enum class Command
    {
        Request,
        Claim,
        TakeOwed,
    };
    using CommandSender = std::function<void(Command, const std::string&)>;

    static CHnmoTopUpMilestonesWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void Claim(const std::string& id);
    void TakeOwed();

    void SetSenderForTesting(CommandSender sender) { m_SenderForTesting = std::move(sender); }
    const TopUpMilestonesRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoTopUpMilestonesWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, TopUpMilestonesRmlModel& model);
    void RefreshLabels();
    void Send(Command command, const std::string& argument = {});

    bool m_Open = false;
    CommandSender m_SenderForTesting;
    UI::RmlBridge::ThemedView<TopUpMilestonesRmlModel> m_View{
        "topup_milestones_window",
        [this](Rml::DataModelConstructor& c, TopUpMilestonesRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/topup_milestones_window.rml"}}};
};
} // namespace mu::ui::hnmo
