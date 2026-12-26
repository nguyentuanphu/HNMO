#pragma once

#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlThemedView.h"

#include <cstddef>
#include <cstdint>
#include <functional>
#include <string>
#include <vector>

namespace mu::ui::hnmo
{
// One line of a table, or the name of the event above its lines.
struct RankingRowItem
{
    bool isHead = false;
    bool isMine = false;
    Rml::String rank;
    Rml::String name;
    Rml::String className;
    Rml::String first;
    Rml::String second;
    Rml::String third;
    bool operator==(const RankingRowItem&) const = default;
};

struct RankingRmlModel
{
    bool loading = true;
    bool isOff = false;
    bool isEmpty = false;
    bool hasByClass = false;
    bool hasDefeated = false;
    bool hasPlayTime = false;
    bool hasOnline = false;
    bool hasGuilds = false;
    bool hasEvents = false;
    bool hasClass = true;
    bool hasThird = true;
    bool isScoreFirst = false;
    int tab = 0;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String offLabel;
    Rml::String emptyLabel;
    Rml::String mineText;
    Rml::String updatedText;
    Rml::String charactersTab;
    Rml::String byClassTab;
    Rml::String defeatedTab;
    Rml::String playTimeTab;
    Rml::String onlineTab;
    Rml::String guildsTab;
    Rml::String eventsTab;
    Rml::String nameHead;
    Rml::String classHead;
    Rml::String firstHead;
    Rml::String secondHead;
    Rml::String thirdHead;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<RankingRowItem> rows;
};

// The best characters, the players online, the guilds and the events (F5 46 asks, F5 47 answers).
class CHnmoRankingWindow
{
public:
    using RequestSender = std::function<void()>;
    enum Tab
    {
        Characters = 0,
        ByClass = 1,
        Defeated = 2,
        PlayTime = 3,
        Online = 4,
        Guilds = 5,
        Events = 6,
    };

    static CHnmoRankingWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void Refresh();
    void SelectTab(int tab);

    void SetRequestSenderForTesting(RequestSender sender) { m_RequestSenderForTesting = std::move(sender); }
    const RankingRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoRankingWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, RankingRmlModel& model);
    void RefreshLabels();
    void ShowAnswer();

    bool m_Open = false;
    int m_Tab = Characters;
    nlohmann::json m_Answer; // the last one: another tab shows it without asking again
    RequestSender m_RequestSenderForTesting;
    UI::RmlBridge::ThemedView<RankingRmlModel> m_View{
        "ranking_window",
        [this](Rml::DataModelConstructor& c, RankingRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/ranking_window.rml"}}};
};
} // namespace mu::ui::hnmo
