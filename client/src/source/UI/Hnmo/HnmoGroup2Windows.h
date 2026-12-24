#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include "json.hpp"

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace mu::ui::hnmo
{
struct OnboardingOwedItem
{
    Rml::String line;
    bool operator==(const OnboardingOwedItem&) const = default;
};

struct OnboardingStepItem
{
    Rml::String id;
    Rml::String line;
    bool done = false;
    bool current = false;
    bool operator==(const OnboardingStepItem&) const = default;
};

struct OnboardingRmlModel
{
    bool loading = true;
    bool running = false;
    bool hasOwed = false;
    bool hasSteps = false;
    bool canSkipStep = false;
    // The web game places the guide on a touch screen; the desktop leaves it at its own place.
    bool positioned = false;
    float rootX = 0.f;
    float rootY = 0.f;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String stepHead;
    Rml::String stepTitle;
    Rml::String stepHint;
    Rml::String whereText;
    Rml::String countText;
    Rml::String rewardText;
    Rml::String statusText;
    Rml::String owedHead;
    Rml::String claimLabel;
    Rml::String stepsHead;
    Rml::String finalText;
    Rml::String skipStepLabel;
    Rml::String skipLabel;
    Rml::String closeLabel;
    Rml::String progressWidth{"0%"};
    std::vector<OnboardingOwedItem> owed;
    std::vector<OnboardingStepItem> steps;
};

class CHnmoOnboardingWindow
{
public:
    static CHnmoOnboardingWindow& Instance();

    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    const OnboardingRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoOnboardingWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, OnboardingRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    bool m_SkipAsked = false; // skipping ends the guide for good, so it takes a second press
    UI::RmlBridge::ThemedView<OnboardingRmlModel> m_View{
        "hnmo_onboarding",
        [this](Rml::DataModelConstructor& c, OnboardingRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/hnmo_onboarding.rml"}}};
};

struct MissionRowItem
{
    Rml::String id;
    Rml::String title;
    Rml::String reward;
    Rml::String count;
    Rml::String fillWidth{"0%"};
    Rml::String state;
    bool done = false;
    bool claimable = false;
    bool claimed = false;
    bool operator==(const MissionRowItem&) const = default;
};

struct MissionDayItem
{
    Rml::String label;
    Rml::String coins;
    bool claimed = false;
    bool next = false;
    bool big = false;
    bool operator==(const MissionDayItem&) const = default;
};

struct MissionsRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    bool streakClaimable = false;
    bool calendarOn = false;
    bool calendarClaimable = false;
    bool onlineOn = false;
    bool milestonesOn = false;
    bool inviteOn = false;
    bool canInvite = false;
    Rml::String title;
    Rml::String tab{"daily"};
    Rml::String dailyLabel;
    Rml::String weeklyLabel;
    Rml::String coinsLabel;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String claimLabel;
    Rml::String resetText;
    Rml::String streakHead;
    Rml::String streakText;
    Rml::String calendarHead;
    Rml::String calendarText;
    Rml::String earnedHead;
    Rml::String onlineText;
    Rml::String earnedText;
    Rml::String milestonesText;
    Rml::String inviteHead;
    Rml::String inviteText;
    Rml::String inviteCode;
    Rml::String inviteButton;
    Rml::String inviteInput;
    Rml::String invitePlaceholder;
    Rml::String closeLabel;
    std::vector<MissionRowItem> rows;
    std::vector<MissionDayItem> days;
};

class CHnmoMissionsWindow
{
public:
    static CHnmoMissionsWindow& Instance();

    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    void ShowTab(const std::string& tab);
    const MissionsRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoMissionsWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, MissionsRmlModel& model);
    void Fill();
    void RefreshLabels();

    bool m_Open = false;
    nlohmann::json m_Board = nlohmann::json::object();
    UI::RmlBridge::ThemedView<MissionsRmlModel> m_View{
        "hnmo_missions",
        [this](Rml::DataModelConstructor& c, MissionsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/hnmo_missions.rml"}}};
};

struct GuideSectionItem
{
    Rml::String heading;
    Rml::String body;
    bool operator==(const GuideSectionItem&) const = default;
};

struct GuideRmlModel
{
    Rml::String title;
    Rml::String onboardingLabel;
    Rml::String missionsLabel;
    Rml::String closeLabel;
    std::vector<GuideSectionItem> sections;
    bool hasOnboarding = false;
    bool hasMissions = false;
};

class CHnmoGuideWindow
{
public:
    static CHnmoGuideWindow& Instance();

    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }

private:
    CHnmoGuideWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, GuideRmlModel& model);
    void SyncContent();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<GuideRmlModel> m_View{
        "guide_window",
        [this](Rml::DataModelConstructor& c, GuideRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/guide_window.rml"}}};
};
} // namespace mu::ui::hnmo
