#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace mu::ui::hnmo
{
struct DropGuideRowItem
{
    Rml::String title;
    Rml::String sub;
    Rml::String badge;
    bool operator==(const DropGuideRowItem&) const = default;
};

struct DropGuideResultItem
{
    int group = 0;
    int number = 0;
    Rml::String name;
    bool operator==(const DropGuideResultItem&) const = default;
};

struct DropGuideRmlModel
{
    bool loading = false;
    bool isEmpty = true;
    bool hasResults = false;
    Rml::String title;
    Rml::String query;
    Rml::String searchLabel;
    Rml::String itemTitle;
    Rml::String emptyLabel;
    Rml::String closeLabel;
    std::vector<DropGuideResultItem> results;
    std::vector<DropGuideRowItem> rows;
};

// In-game Drop Guide window (C2 F5 89 / C2 F5 8A), 1:1 with web dropGuideWindow.ts.
// Uses the shared hnmo_window.rml template and strictly live server GameConfiguration answers.
class CHnmoDropGuideWindow
{
public:
    static CHnmoDropGuideWindow& Instance();
    void Open();
    void OpenForItem(int group, int number);
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    void ResetSession();

    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoDropGuideWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, DropGuideRmlModel& model);
    void RefreshLabels();
    void SendQuery(int group, int number, const std::string& q);

    UI::RmlBridge::RmlThemedView<DropGuideRmlModel> m_View{"drop_guide_window", "drop_guide_window",
                                                           [this](auto& c, auto& m) { BindModel(c, m); }};
    bool m_Open = false;
};
} // namespace mu::ui::hnmo
