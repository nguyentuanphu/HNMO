#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <cstddef>
#include <cstdint>
#include <vector>

namespace mu::ui::hnmo
{
struct SeasonPlanRowItem
{
    Rml::String title;
    Rml::String summary;
    bool operator==(const SeasonPlanRowItem&) const = default;
};

struct SeasonPlanRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<SeasonPlanRowItem> rows;
};

class CHnmoSeasonPlanWindow
{
public:
    static CHnmoSeasonPlanWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoSeasonPlanWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, SeasonPlanRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<SeasonPlanRmlModel> m_View{
        "season_plan_window",
        [this](Rml::DataModelConstructor& c, SeasonPlanRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/season_plan_window.rml"}}};
};

struct MountChainRowItem
{
    Rml::String name;
    Rml::String state;
    bool operator==(const MountChainRowItem&) const = default;
};

struct MountChainRmlModel
{
    bool loading = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String statusText;
    Rml::String claimLabel;
    Rml::String closeLabel;
    std::vector<MountChainRowItem> rows;
};

class CHnmoMountChainWindow
{
public:
    static CHnmoMountChainWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoMountChainWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, MountChainRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<MountChainRmlModel> m_View{
        "mount_chain_window",
        [this](Rml::DataModelConstructor& c, MountChainRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/mount_chain_window.rml"}}};
};

struct VipTierItem
{
    Rml::String name;
    Rml::String perks;
    bool operator==(const VipTierItem&) const = default;
};

struct VipRmlModel
{
    bool loading = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String statusText;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<VipTierItem> tiers;
};

class CHnmoVipWindow
{
public:
    static CHnmoVipWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoVipWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, VipRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<VipRmlModel> m_View{
        "vip_window",
        [this](Rml::DataModelConstructor& c, VipRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/vip_window.rml"}}};
};

struct BugReportRmlModel
{
    Rml::String title;
    Rml::String promptText;
    Rml::String reportInput;
    Rml::String statusText;
    Rml::String submitLabel;
    Rml::String closeLabel;
};

class CHnmoBugReportWindow
{
public:
    static CHnmoBugReportWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoBugReportWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, BugReportRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<BugReportRmlModel> m_View{
        "bug_report_window",
        [this](Rml::DataModelConstructor& c, BugReportRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/bug_report_window.rml"}}};
};

struct NewsRowItem
{
    Rml::String title;
    Rml::String body;
    bool operator==(const NewsRowItem&) const = default;
};

struct NewsRmlModel
{
    bool isEmpty = true;
    Rml::String title;
    Rml::String emptyLabel;
    Rml::String closeLabel;
    std::vector<NewsRowItem> rows;
};

class CHnmoNewsWindow
{
public:
    static CHnmoNewsWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoNewsWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, NewsRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<NewsRmlModel> m_View{
        "news_window",
        [this](Rml::DataModelConstructor& c, NewsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/news_window.rml"}}};
};

struct SettingsRmlModel
{
    Rml::String title;
    Rml::String soundText;
    Rml::String musicText;
    Rml::String toggleLabel;
    Rml::String closeLabel;
};

class CHnmoSettingsWindow
{
public:
    static CHnmoSettingsWindow& Instance();
    void Open();
    void Close();

private:
    CHnmoSettingsWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, SettingsRmlModel& model);
    void SyncContent();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<SettingsRmlModel> m_View{
        "settings_window",
        [this](Rml::DataModelConstructor& c, SettingsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/settings_window.rml"}}};
};
} // namespace mu::ui::hnmo
