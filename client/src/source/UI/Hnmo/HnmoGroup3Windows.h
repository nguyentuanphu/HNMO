#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <cstddef>
#include <cstdint>
#include <vector>

namespace mu::ui::hnmo
{
struct HnmoLineItem
{
    Rml::String line;
    bool operator==(const HnmoLineItem&) const = default;
};

struct WorldBossRowItem
{
    Rml::String id;
    Rml::String name;
    Rml::String map;
    Rml::String status;
    Rml::String when;
    Rml::String mine;
    bool alive = false;
    std::vector<HnmoLineItem> top;
    bool operator==(const WorldBossRowItem&) const = default;
};

struct WorldBossesRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    bool hasOwed = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String owedHead;
    Rml::String claimLabel;
    Rml::String closeLabel;
    Rml::String pointsText;
    Rml::String hintText;
    std::vector<WorldBossRowItem> rows;
    std::vector<HnmoLineItem> owed;
};

class CHnmoWorldBossWindow
{
public:
    static CHnmoWorldBossWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoWorldBossWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, WorldBossesRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<WorldBossesRmlModel> m_View{
        "hnmo_world_bosses",
        [this](Rml::DataModelConstructor& c, WorldBossesRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/hnmo_world_bosses.rml"}}};
};

struct TopRaceRowItem
{
    Rml::String id;
    Rml::String title;
    Rml::String about;
    Rml::String time;
    Rml::String when;
    Rml::String mine;
    std::vector<HnmoLineItem> top;
    std::vector<HnmoLineItem> prizes;
    bool operator==(const TopRaceRowItem&) const = default;
};

struct TopRacesRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    bool hasUpcoming = false;
    bool hasHistory = false;
    bool hasOwed = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String upcomingHead;
    Rml::String historyHead;
    Rml::String owedHead;
    Rml::String claimLabel;
    Rml::String closeLabel;
    Rml::String hintText;
    std::vector<TopRaceRowItem> rows;
    std::vector<HnmoLineItem> upcoming;
    std::vector<HnmoLineItem> history;
    std::vector<HnmoLineItem> owed;
};

class CHnmoTopRacesWindow
{
public:
    static CHnmoTopRacesWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoTopRacesWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, TopRacesRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<TopRacesRmlModel> m_View{
        "hnmo_top_races",
        [this](Rml::DataModelConstructor& c, TopRacesRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/hnmo_top_races.rml"}}};
};

struct TimetableRowItem
{
    Rml::String name;
    Rml::String time;
    Rml::String status;
    Rml::String maps;
    Rml::String drops;
    bool active = false;
    bool operator==(const TimetableRowItem&) const = default;
};

struct TimetableRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<TimetableRowItem> rows;
};

class CHnmoTimetableWindow
{
public:
    static CHnmoTimetableWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    const TimetableRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoTimetableWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, TimetableRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<TimetableRmlModel> m_View{
        "timetable_window",
        [this](Rml::DataModelConstructor& c, TimetableRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/timetable_window.rml"}}};
};

struct LuckyNumberRmlModel
{
    bool loading = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String roundText;
    Rml::String poolText;
    Rml::String myPicksText;
    Rml::String pickInput;
    Rml::String statusText;
    Rml::String buyLabel;
    Rml::String claimLabel;
    Rml::String closeLabel;
};

class CHnmoLuckyNumberWindow
{
public:
    static CHnmoLuckyNumberWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoLuckyNumberWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, LuckyNumberRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<LuckyNumberRmlModel> m_View{
        "lucky_number_window",
        [this](Rml::DataModelConstructor& c, LuckyNumberRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/lucky_number_window.rml"}}};
};
} // namespace mu::ui::hnmo
