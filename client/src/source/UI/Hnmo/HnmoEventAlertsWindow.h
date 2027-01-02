#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <string>
#include <vector>

namespace mu::ui::hnmo
{
struct EventAlertCategoryItem
{
    Rml::String key;
    Rml::String label;
    Rml::String stateLabel;
    bool enabled = true;
    bool operator==(const EventAlertCategoryItem&) const = default;
};

struct EventAlertsRmlModel
{
    Rml::String title;
    Rml::String introText;
    Rml::String enableLabel;
    Rml::String unsubscribeLabel;
    Rml::String closeLabel;
    Rml::String statusText;
    bool subscribed = false;
    int leadTimeMinutes = 5;
    std::vector<EventAlertCategoryItem> categories;
};

class CHnmoEventAlertsWindow
{
public:
    static CHnmoEventAlertsWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    void ToggleCategory(const std::string& key);
    void EnableAlerts();
    void Unsubscribe();
    void SetLeadTimeMinutes(int minutes);
    const EventAlertsRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoEventAlertsWindow();
    void BindModel(Rml::DataModelConstructor& c, EventAlertsRmlModel& model);
    void RefreshLabels();
    void RebuildCategories();

    bool m_Open = false;
    bool m_Subscribed = false;
    int m_LeadTimeMinutes = 5;
    std::vector<std::pair<std::string, bool>> m_Selection;
    UI::RmlBridge::ThemedView<EventAlertsRmlModel> m_View{
        "event_alerts_window",
        [this](Rml::DataModelConstructor& c, EventAlertsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/event_alerts_window.rml"}}};
};
} // namespace mu::ui::hnmo
